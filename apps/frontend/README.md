# frontend

The Vue app: a static build, the same for every environment. It asks `GET /api/config` who the identity provider is.

## Run it

```bash
docker compose --file ../compose.yaml up --build --detach   # the API and Keycloak
npm ci
npm run dev                                                 # http://localhost:5173, /api goes to the API
```

Demo users: `customer-1`, `staff-bistro`, `admin` and more; the password of each is `dishpatch`.

## Checks

| Command                       | What                                                                                |
| ----------------------------- | ----------------------------------------------------------------------------------- |
| `npm run types:check`         | `src/api/schema.d.ts` fits `../api/openapi.json`                                    |
| `npm run lint`                | ESLint with the type-checked rules                                                  |
| `npm run typecheck`           | `vue-tsc`, strict                                                                   |
| `npm test`                    | unit tests                                                                          |
| `../scripts/browser-check.sh` | the production build in a real browser, against the whole stack, under a strict CSP |

After a change of the API, both files are made again:

```bash
cd .. && DISHPATCH_UPDATE_FILES=1 dotnet test --project api/tests/Dishpatch.Api.Tests --filter-method '*openapi_file*'
cd frontend && npm run types
```

## What it needs from the platform

- `index.html` for every path that is not a file (the app has its own routes), and `/api/*` to the backend.
- `index.html` without caching; `/assets/*` can be cached for ever, because the names hold a hash.
- This Content-Security-Policy, which the browser check uses too (`vite.config.ts`):

```text
default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self';
connect-src 'self' <the identity provider>; base-uri 'none'; form-action 'none'; frame-ancestors 'none'
```

- `connect-src` for Cognito needs **two** addresses: the issuer (`https://cognito-idp.<region>.amazonaws.com`) and the
  sign-in domain, where the token endpoint is.
- At the identity provider: the callback `<address>/signed-in`, and `<address>/` after signing out.
