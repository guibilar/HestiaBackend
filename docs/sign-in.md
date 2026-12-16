# Sign-in

Decision D5, built in T03. The **Identity** module (`src/Modules/Identity/`, schema `identity`) signs users in for the
whole host. It took over the sign-in code of the old finance service. The clients do not change: the same
`/api/Auth/*` endpoints, the same answers, and the same `finance_session` cookie.

- **Session cookie** `finance_session`: HttpOnly, SameSite=Strict, `Secure` behind HTTPS, and always `Secure` with
  `AlwaysSecureCookie` (the Docker stack sets it). The cookie carries only a
  session key. The sessions are in the table `identity.UserSessions`, so sign-out, a password change, and "sign out
  other devices" end them on the server. A session lasts 14 days of inactivity ("remember me"), or until the browser
  closes.
- **Lockout**: 5 wrong passwords for a user name from one client address lock out that address, for that name, for 15
  minutes; other addresses can still sign in, so a stranger cannot lock out the owner. 20 wrong passwords from all
  addresses together lock the account itself for 15 minutes. A user name that does not exist gets the same answers.
- **Rate limit**: 10 password tries per minute per client address (the address from nginx, see `ReverseProxy`).
- **Read-only token** (`Identity:ReadOnlyToken`, at least 32 characters): `Authorization: Bearer <token>` reads
  everything and changes nothing. It can call every GET, and the POST endpoints that only read (`[ReadOnlyQuery]` in Finance, `.ReadOnlyQuery()` in a module).
  Other requests get 403.
- **Feed token** (`Identity:FeedToken`, at least 32 characters, not the read-only token): for a calendar app that cannot
  send a header. `?token=<feed token>` signs in only a GET to an endpoint that allows it (`.AllowFeedToken()`, today only
  `GET /api/calendar/feed.ics`), with the read-only scope. Everywhere else the token does nothing. The token is in the
  URL, so it can be in the logs of a proxy: keep it apart from the read-only token, and change it if the URL leaks.
- **The scope of the user** (T60): `GET /api/Auth/me` and `POST /api/Auth/login` answer
  `{ "username": "...", "scope": "full" }`. The scope is `full` for a cookie user, and `read-only` for the read-only
  token. It comes from the same rule as the authorization (`HestiaUser.ScopeOf`). The clients read it after the
  sign-in and hide their write actions for a `read-only` user. An old client ignores the field.
- **Every endpoint needs a signed-in user**, unless it allows anonymous users (only the sign-in and the health checks).
  A module does nothing for this. In a module endpoint, the user is the normal `HttpContext.User`. A module endpoint
  that only reads, but uses POST, can be open to the read-only token: `.ReadOnlyQuery()` (`Hestia.Platform.Auth`).
- The data protection keys (they encrypt the cookie) are in the table `identity.DataProtectionKeys`, so sessions survive
  a new container.

Settings (section `Identity`):

| Setting | Docker (`.env`) | Description |
| --- | --- | --- |
| `InitialUser:Username`, `InitialUser:Password` | `HESTIA_USERNAME`, `HESTIA_PASSWORD` | Optional. The host makes this account when it starts, if it does not exist. The password needs 12 characters or more. |
| `InitialUser:ResetPassword` | `HESTIA_RESET_PASSWORD` | `true` sets the password again (and ends a lockout) at the next start. Remove it after use. |
| `ReadOnlyToken` | `HESTIA_READONLY_TOKEN` | Optional. Empty turns the read-only token off. |
| `FeedToken` | `HESTIA_FEED_TOKEN` | Optional. Empty turns the calendar feed off (it then needs a cookie or the read-only token). |
| `AlwaysSecureCookie` | `HESTIA_SECURE_COOKIE` (default `true`) | `true`: the session cookie is always `Secure`, even when a proxy drops `X-Forwarded-Proto`. The default outside Docker is `false` (development over plain HTTP). |

## Move the account from the old finance database (one time)

The command `import-finance-user` reads the account and its password hash from the table `AspNetUsers` of the old
finance database. Run it before `scripts/migrate-finance-data.sql`, because the script drops that table.

```bash
docker exec postgres-db psql -U postgres -d FinanceDb --no-align --tuples-only -c \
  'SELECT row_to_json(u) FROM (SELECT "Id", "UserName", "PasswordHash" FROM "AspNetUsers") u' \
  | docker compose run --rm -T hestia-api import-finance-user
```

The command prints one line for each account (`Imported the account ...`). It is safe to run it again.
