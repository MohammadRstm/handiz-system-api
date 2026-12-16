# Deployment

Development doesn't change: the API runs from its launch profile with user secrets, and only MySQL and Mailpit run
in Docker (`docker-compose.yml`, see [local-development.md](local-development.md)). Everything below is production
only.

## What runs in production

One server running Docker, with the stack in `deploy/docker-compose.prod.yml`:

```
Visitor ──HTTPS :443──▶ caddy (certificate, HSTS) ──▶ web: the client's nginx ──/api, /hubs──▶ api :8080 ──▶ db (MySQL 8.4)
                        (proxy network 172.30.0.0/24)                                    (data network: no route outside)
Website visitor ──HTTPS :443──▶ caddy ──▶ website: the website's nginx ──/api/public/website/ only──▶ api :8080
```

| Service | Image | What it does |
|---|---|---|
| `caddy` | `caddy:2.11-alpine` | HTTPS for `PUBLIC_DOMAIN` and `WEBSITE_DOMAIN` (and `www.` of it, redirected to the bare domain). It gets and renews the certificates by itself, redirects HTTP to HTTPS, sends HSTS and keeps no access log. The only service with published ports (80 and 443). Config: `deploy/Caddyfile`. |
| `website` | `ghcr.io/mohammadrstm/id-indetails-website` | The company's public website (its own repo): nginx serving the static site and passing only `/api/public/website/` to the API, so it needs no CORS. Deployed by the website's own Publish workflow, not by `deploy.sh` (see below). |
| `web` | `ghcr.io/mohammadrstm/id-indetails-client` | Serves the app and proxies `/api` and `/hubs` to the API, so the browser sees one origin (the refresh cookie is `SameSite=Strict`). |
| `api` | `ghcr.io/mohammadrstm/id-indetails-api` | The API: Production environment, plain HTTP on 8080, an unprivileged user, a read-only filesystem, uploads on the `files` volume. |
| `migrations` | `ghcr.io/mohammadrstm/id-indetails-migrations` | The EF Core migrations of that API version as one executable. The deploy runs it before starting the new API. |
| `db` | `mysql:8.4` | The database, on the `db_data` volume, reachable only from the API and the migrations. It keeps 768 MB of data in memory (`--innodb-buffer-pool-size`, the default is 128 MB), about 1 GB in all beside the API's 2 GB. |

The API adds each day's LBP exchange rate from `https://open.er-api.com` by itself, so it needs outbound HTTPS there. The feed runs with its defaults and has no line in the server's `.env` ([billing.md](billing.md#the-daily-feed)).

### The public website

- **Its own domain:** `WEBSITE_DOMAIN` in the server's `.env` is the bare domain. Its DNS, and `www.`'s, point at this server like the app's; Caddy gets both certificates once they resolve.
- **Off until set:** while `WEBSITE_DOMAIN` is empty, Caddy uses `localhost` for it (signed by Caddy itself, reachable only inside the server), so deploys work before the website exists.
- **Its own deploys:** the website's Publish workflow builds its image (`sha-<7>`), writes `WEBSITE_TAG` into the server's `.env`, then pulls and starts the `website` service alone (`up -d --no-deps website`). It logs in to GHCR with that run's token and logs out again. `deploy.sh` never pulls or restarts it, and works with `WEBSITE_TAG` empty.
- **Turning it on:** with DNS in place, set `WEBSITE_DOMAIN` (and `WEBSITE_TAG`, if the website workflow hasn't yet), then run the Deploy workflow, which reloads Caddy with the new domain.
- **Its address in what it tells search engines:** the API builds the website's canonical links, sitemap and link
  previews on `Website__PublicUrl`, which the compose file sets to `https://${WEBSITE_DOMAIN}`
  ([website.md](website.md#search-engines)).
- **The visitor's address:** the chain (Caddy, then the website's nginx, then the API) is as deep as the app's. Both proxies are on the proxy network the API trusts, so rate limits and the contact form see the visitor's address.

No access logs carry query strings: Caddy keeps none, and nginx logs paths only. The live connection carries the
access token as `?access_token=`, and sign-up and reset links carry theirs in the URL.

### Images (`Dockerfile`)

- `runtime`: `dotnet publish` on `mcr.microsoft.com/dotnet/sdk:10.0`, run on `aspnet:10.0` (Ubuntu 24.04, with the
  Beirut time zone).
  - It runs as the image's unprivileged user.
  - `ASPNETCORE_ENVIRONMENT=Production` is set, and diagnostics are off.
  - Its health check calls `GET /health`.
- `migrations`: `dotnet ef migrations bundle`. The bundle is built with a placeholder connection string because it
  needs only the model; when it runs, it reads the real one from `ConnectionStrings__Default`, like the API. That keeps the password off the
  command line.

### What production checks at start-up

The API refuses to start in Production with development settings:

- `Frontend:BaseUrl` must be a public https address, because emailed links use it.
- `Email:Host` must be a real SMTP server, and `Email:FromAddress` must not end in `.local`.
- `Cors:AllowedOrigins` may hold only public https origins. It's normally empty, since the browser never calls the
  API cross-origin.
- `Proxy:KnownNetworks` must be set. `X-Forwarded-For` and `X-Forwarded-Proto` are trusted only from those networks,
  so the rate limits and logs see the visitor, not nginx. The compose file sets the proxy network
  `172.30.0.0/24`, or `PROXY_SUBNET` where another Docker network already uses that range.
- As in development, the connection string and a JWT signing key of at least 32 characters are required.
- With `GoogleAnalytics:Enabled` true, a numeric `GoogleAnalytics:PropertyId` and a service account's JSON key in
  `GoogleAnalytics:ServiceAccountKeyBase64` are required (`GA_ENABLED`, `GA_PROPERTY_ID`, `GA_SERVICE_ACCOUNT_KEY_BASE64`;
  off by default, see [website.md](website.md#analytics)).
- With `Social:Meta:Enabled` true, the Meta app's ID and secret, the access token and the Facebook Page's ID are
  required (`META_ENABLED`, `META_APP_ID`, `META_APP_SECRET`, `META_ACCESS_TOKEN`, `META_PAGE_ID`; off by default, see
  [social-media.md](social-media.md#setting-it-up)).
- With `Social:Higgsfield:Enabled` true, Higgsfield's key id and secret are required (`HIGGSFIELD_ENABLED`,
  `HIGGSFIELD_KEY_ID`, `HIGGSFIELD_KEY_SECRET`, and `HIGGSFIELD_MONTHLY_CAP_USD`, 50 by default; off by default, see
  [social-media.md](social-media.md#made-with-higgsfield)). It needs the content store. The demo may use it with its own key ([demo.md](demo.md#higgsfield)).
- With `Research:Exa:Enabled` true, `Research:Exa:ApiKey` is required (`RESEARCH_EXA_ENABLED`, `RESEARCH_EXA_API_KEY`;
  off by default). Lead Search's Anthropic key is `LEAD_SEARCH_ANTHROPIC_API_KEY`; without it its searches can't
  start. See [research.md](research.md#keys-and-settings).
- With `Proton:Enabled` true, `Proton:ApiKey` is required (`PROTON_ENABLED`, `PROTON_API_KEY` and
  `PROTON_MONTHLY_BUDGET_USD` in the server's `.env`; Proton is off by default, see [proton.md](proton.md)).
- With `Proton:Voice:Enabled` true, `Proton:Voice:ApiKey` (an OpenAI project key) is required
  (`PROTON_VOICE_ENABLED`, `PROTON_VOICE_API_KEY`). The web server's `Permissions-Policy` must allow the microphone
  on the app's own origin (`microphone=(self)`).
- `ContentStore:Provider` can't be `Local`, and with `R2` its four settings are required (`R2_ACCOUNT_ID`, `R2_BUCKET`, `R2_ACCESS_KEY_ID`, `R2_SECRET_ACCESS_KEY` in the server's `.env`). See [content-storage.md](content-storage.md).
- `Demo:Enabled` is off (production's `.env` never sets it). On the public demo server it allows the `Local` store and
  Mailpit, and it is refused unless the database is the demo's own. See [demo.md](demo.md).

The compose file leaves the SMTP and R2 settings optional, so the demo server can share it: the checks above are what
require them in production.

The refresh cookie is always `HttpOnly`, `Secure` and `SameSite=Strict`, on `/api/auth` only. `GET /health`
answers only `Healthy` or `Unhealthy` (whether the database answers). It isn't public, because nginx doesn't proxy it;
`GET /api/health` answers the same for anyone, for an uptime monitor (see Monitoring), under the anonymous rate limit.
Every API answer carries `Cache-Control: no-store` (unless an endpoint sets its own) and `X-Content-Type-Options:
nosniff`. Request bodies are limited to 1 MB (uploads to 101 MB, on `/api/files` only), in nginx and in the API.

## Preparing the server and GitHub (once)

Follow [server-setup.md](server-setup.md):
- the server, the firewall and Docker;
- the deploy key and the pinned host key;
- the server's `.env`;
- the `production` environment and its secrets, and `CLIENT_REPO_TOKEN`;
- the first deployment and super admin;
- nightly backups.

Afterwards, protect `master`: require a pull request and the CI checks **Build and tests (1/2)**, **Build and tests
(2/2)** and **Docker images**.
CI doesn't run for changes to documentation or the load-test scripts alone (`paths-ignore` in `ci.yml`), so such a pull
request never gets those checks and needs an administrator to merge it. (Branch protection on a private repository
needs GitHub Pro.)

CI's three jobs run side by side.
- **The tests:** two machines share them, each with its own MySQL. The first runs the unit tests and every other
  integration test file; the second runs every integration test the first doesn't, so none is left out.
- **ffmpeg** (for the tests that read and make real videos, which skip without it) is a static build kept in the Actions cache for the month. It is installed on the first of the two test machines only, so an integration test that needs it runs only when its class lands there.
- **The images:** CI fetches their Ubuntu security fixes afresh once a day (the `SECURITY_REFRESH` build argument)
  rather than on every run. A deployment builds those layers uncached every time.

## Deploying

Actions → **Deploy** → Run workflow:

- `target`: `demo` (the public demo server, [demo.md](demo.md)), the only one in the Handiz system. ID InDetails's
  production deploys from ID-Indetails-api, never from here.
- `api_ref` and `client_ref` are the branch, tag or commit to build (default `master` and `main`).
- Approve the run when the `demo` environment asks.

The workflow:

1. Builds the API, the migrations and the client, tags them `sha-<7>` of their commit, and pushes them to GHCR.
2. For each chosen server, with that GitHub environment's own secrets (`DEPLOY_HOST`, `DEPLOY_USER`, `DEPLOY_SSH_KEY`,
   `DEPLOY_KNOWN_HOSTS`, variable `DEPLOY_PATH`), one deployment per server at a time: copies `docker-compose.prod.yml`,
   `Caddyfile`, `deploy.sh`, `backup.sh` and `api-db-user.sh` to the server (the demo also gets
   `docker-compose.demo.yml`, `docker-compose.host-proxy.yml`, `demo-reset.sh`, `demo-load.sh` and `caddy-demo/`), and logs in to GHCR with the job's
   short-lived token, passed on stdin and logged out afterwards. One server failing doesn't stop the other's.
3. Runs `deploy.sh`: pull, start the database, make sure the API's own database user exists (`api-db-user.sh`), migrate,
   replace the API and the client and wait until both are healthy, then start and reload Caddy (so a changed
   `Caddyfile` applies; skipped on a shared server, whose own nginx stands in for it:
   [demo-server-setup.md](demo-server-setup.md#on-a-shared-server)). It records the deployed tags in `deployed.env`.

**This is an in-place deployment, not blue-green.** There is one API and one client container; Compose stops each
and starts its replacement under the same name. While the new API starts and passes its health check, `/api` and
`/hubs` answer 502 (half a minute or so), and while the client is replaced the site does too. The browser client
retries and the live connection reconnects, so people mostly see a short pause. If the new API never becomes
healthy, the deployment fails and the broken version stays up until the previous tags are deployed again (below).

The running API connects to MySQL as `MYSQL_API_USER`, which may read and write rows but not change the schema. Only
the migrations connect as the schema owner (`MYSQL_USER`).
4. Writes the deployed image tags in the run's summary.

Only one deployment runs at a time; a second one waits. Running it again with the same tags is safe.

## Rolling back

Run Deploy with **both** `api_tag` and `client_tag` set to tags from an earlier run's summary (or the package pages
in GHCR); for the side that doesn't change, give the tag that runs now (`deployed.env` on the server). A rollback
builds nothing: it deploys published images only, so no new code or migration slips in.

A migration isn't undone by deploying an older API: the older API runs on the newer schema. That works when every
migration since that version only added things. Some past migrations did remove or rename (`ExecutionPricingAndWorkingTime`,
`DropProjectMembers`, `RemoveSeededTeams`, `OverheadGroups`), so rolling back across them needs the database
restored from a backup taken before the deployment (docs/server-setup.md), losing what was written since. Write new
migrations to add first and remove only in a later release, and say so in a migration's pull request when it can't.
No backup is taken automatically before migrating yet; take one by hand (`./backup.sh`) before a deployment with a
migration that removes anything.

## Logs and status

- The run's log and summary in Actions show what was deployed and where it failed.
- On the server, `docker compose -f docker-compose.prod.yml ps` and `… logs api web`. API logs never contain tokens
  or passwords. nginx logs carry no query strings or referrers. Every container's log is rotated (5 × 10 MB,
  compressed; the API's 5 × 50 MB, since errors are traced back from it), so logs can't fill the disk.
- **API log lines are JSON**, one per line, with a UTC `Timestamp`, the `LogLevel`, the `Category`, the `Message` and
  `Scopes`: the request's `TraceId`, and `UserId` (staff) or `PortalAccountId` (a client) once they are signed in.
- **Every request that fails on the server (5xx) or takes a second or more is logged**, with its path, status, time
  and number of database queries (`RequestCostMiddleware`; the threshold is `Diagnostics__SlowRequestMilliseconds`).
  Quick, successful requests are not.

### Tracing an error back

- **From a person's report.** An error on our side shows the person a reference, such as "(ref 4bf92f35)": the start of
  the error response's trace id. Its "Contact the developer" link sends that reference and the error's time with the
  person's message, and every message also carries the references of the requests that failed lately in their
  browser. Every line that request wrote has that trace id:

  ```bash
  docker compose -f docker-compose.prod.yml logs api | grep 4bf92f35
  ```

- **Everything one person did that went wrong:** `… logs api | grep '"UserId":"42"'` (a client:
  `"PortalAccountId":"7"`).
- **All server errors:** `… logs api | grep '"LogLevel":"Error"'`, and slow requests `'"LogLevel":"Warning"'`.
- **Who changed what** (a project's status, a payment, a role) is in the activity feed and its `activity_events` table,
  not in the log.
- Security events (refused sign-ins, rate limits reached, replayed refresh tokens) are warnings under the
  `ID_Indetails.api.Security` category, with the user id or the visitor's IP: `… logs api | grep Security`.

## Monitoring

Nothing on the server tells anyone when something breaks; set these up outside it:

- **Uptime:** point a monitor (UptimeRobot, Better Stack or similar; their free plans do) at
  `https://<PUBLIC_DOMAIN>/api/health` every 5 minutes. It answers `200 Healthy` when the API and the database
  respond, `503 Unhealthy` otherwise, and nothing else. Alert by email after two failures. The same monitor can
  watch the certificate's expiry (Let's Encrypt no longer emails about it).
- **Backups:** have the nightly cron ping a heartbeat (healthchecks.io or similar) after `backup.sh` succeeds, so a
  missed or failed backup is noticed.
- **Disk:** an alert at 80% full (most VPS providers offer one), since MySQL stops when the disk is full.
- **Deploys:** GitHub emails whoever ran Deploy when it fails.
- **Errors:** what to alert on in the logs, once they're shipped somewhere: `Error` level from the API (unexpected
  errors, failed jobs and emails), repeated 5xx, and bursts of `ID_Indetails.api.Security` warnings.
