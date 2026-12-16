#!/bin/sh
# Checks a running host end to end: health, sign-in, the session cookie, a module call, a finance call, and sign-out.
# Usage: docker/smoke-test.sh [base-url] (default http://localhost:5097)
# The account comes from HESTIA_USERNAME and HESTIA_PASSWORD, as in .env.
# Optional: SMOKE_FINANCE_PATH, a finance GET path that answers 200 (default /api/Accounts).
set -u

base=${1:-http://localhost:5097}
user=${HESTIA_USERNAME:?Set HESTIA_USERNAME}
pass=${HESTIA_PASSWORD:?Set HESTIA_PASSWORD}
finance_path=${SMOKE_FINANCE_PATH:-/api/Accounts}
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
failures=0

check() { # description, expected, actual
  if [ "$2" = "$3" ]; then
    echo "ok   $1"
  else
    echo "FAIL $1: expected $2, got $3"
    echo "::error title=Smoke test::$1: expected $2, got $3"
    failures=$((failures + 1))
  fi
}

status() { # curl arguments; prints the status code
  curl -s -o "$work/body" -w '%{http_code}' "$@"
}

has() { # file, case-insensitive pattern; prints yes/no
  if grep -qi -- "$2" "$1"; then echo yes; else echo no; fi
}

login() { # password, extra curl arguments; headers go to $work/headers
  body=$(printf '{"username":"%s","password":"%s"}' "$user" "$1")
  shift
  status -D "$work/headers" -H 'Content-Type: application/json' -d "$body" "$@" "$base/api/Auth/login"
}

check "live" 200 "$(status "$base/health/live")"
check "ready (the database answers)" 200 "$(status "$base/health/ready")"

check "signed out: who am I" 401 "$(status "$base/api/Auth/me")"
check "signed out: a module" 401 "$(status "$base/api/sample/items")"
check "signed out: finance" 401 "$(status "$base$finance_path")"
check "wrong password" 401 "$(login "not-the-$pass")"

check "sign in behind the HTTPS proxy" 200 "$(login "$pass" -H 'X-Forwarded-Proto: https' -c "$work/cookies")"
grep -i '^set-cookie: finance_session=' "$work/headers" > "$work/cookie"
check "session cookie is set" yes "$(has "$work/cookie" 'finance_session=')"
check "session cookie is HttpOnly" yes "$(has "$work/cookie" '; httponly')"
check "session cookie is SameSite=Strict" yes "$(has "$work/cookie" '; samesite=strict')"
check "session cookie is Secure over HTTPS" yes "$(has "$work/cookie" '; secure')"

check "signed in: who am I" 200 "$(status -b "$work/cookies" "$base/api/Auth/me")"
check "signed in: the username comes back" yes "$(has "$work/body" "\"username\":\"$user\"")"
check "signed in: a module" 200 "$(status -b "$work/cookies" "$base/api/sample/items")"
check "signed in: finance" 200 "$(status -b "$work/cookies" "$base$finance_path")"
check "sign out" 204 "$(status -b "$work/cookies" -c "$work/cookies" -X POST "$base/api/Auth/logout")"
check "signed out again" 401 "$(status -b "$work/cookies" "$base/api/Auth/me")"

# Plain HTTP (no proxy header): the Docker stack makes the cookie Secure all the same (HESTIA_SECURE_COOKIE, true
# by default), so a proxy that drops X-Forwarded-Proto cannot make it go over plain HTTP. With false, it is not Secure.
check "sign in over plain HTTP" 200 "$(login "$pass")"
if [ "${HESTIA_SECURE_COOKIE:-true}" = "false" ]; then
  check "session cookie is not Secure over plain HTTP" no "$(has "$work/headers" '^set-cookie: finance_session=.*; secure')"
else
  check "session cookie is Secure over plain HTTP too" yes "$(has "$work/headers" '^set-cookie: finance_session=.*; secure')"
fi

if [ "$failures" -gt 0 ]; then
  echo "$failures check(s) failed"
  exit 1
fi
echo "All checks passed"
