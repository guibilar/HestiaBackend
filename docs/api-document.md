# OpenAPI document

The host describes the endpoints of every module (the Finance module too) at `/openapi/v1.json`, with `/api/Auth/*`
(`CurrentUserDto` has `username` and `scope`). The Angular and Kotlin clients can generate their models from it. Like every endpoint, it needs a signed-in user, for example the read-only token:

```bash
curl -H "Authorization: Bearer $HESTIA_READONLY_TOKEN" http://localhost:5097/openapi/v1.json > hestia-openapi.json
```

**The document in the repository (T48).** `docs/openapi/hestia.json` is the same document, so the clients can read it
without a running host (the web app can check or generate its models from it, T50). The test `OpenApiDocumentTests`
fails in CI when the file is not current, for example after a change to a contract. To update it:

```bash
HESTIA_UPDATE_OPENAPI=1 dotnet test
git add docs/openapi/hestia.json
```
