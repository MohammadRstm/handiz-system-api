# The public demo server

Setting one up: [demo-server-setup.md](demo-server-setup.md).

The Handiz system runs on `https://system.handiz.org` with a lead's demo data, for pitching the system to new companies.
It is built and deployed from this repository and handiz-system-client only; ID InDetails's production never runs it
([upstream.md](upstream.md)). The first lead is BAD.

It sits on a **shared server** next to other apps ([demo-server-setup.md](demo-server-setup.md#on-a-shared-server)):
the user `handizsys`, the folder `/opt/apps/handiz-system`, no Caddy, and the server's own nginx in front of the
system, the lead's website and Mailpit on local ports.

## The switch

`Demo:Enabled` (default off) is the one switch every demo behaviour checks. Only the demo server's `.env` turns it on,
through `deploy/docker-compose.demo.yml`; production's `.env` and compose file never mention it.

With it on:

- The API refuses to start unless the database is the demo's own: its name must be `Demo:DatabaseName`
  (`id_indetails_demo` by default). The switch can never run against real data by mistake.
- The client portal's files stay on the server's disk (`ContentStore:Provider` `Local`, the `portal_content` volume):
  no Cloudflare R2.
- All mail goes to Mailpit (the `mailpit` service), reachable only by the API: no real SMTP, so the production checks on
  `Email:*` don't apply. Pushes are off.
- Meta is answered by `DemoMetaClient`: the company's Facebook Page, Instagram account and ad account look connected,
  publishing and boosting give made-up ids and links, and figures carry on from the last ones stored, a little higher
  each day. The Page and the Instagram handle are named after the company. Leads campaigns bring about one made-up
  enquiry a day. Nothing calls Meta (the compose file's Meta and ad ids are made up).
- Google Analytics is answered by `DemoGoogleAnalyticsClient`: made-up visitors, the same for a given period, that follow
  the website's published projects and the company's name, with each project's views by region (`projectRegions`, for
  the Analytics page and Proton). `GoogleAnalytics:Enabled` stays off.
- The app goes by the lead's name, "BAD.": `docker-compose.demo.yml` sets it for the emails and for Proton
  (`Email:FromName`, `Email:ProductName`) and until a company is saved (`Company:DefaultName`), and the client has its
  own (`src/shared/brand.ts`, `index.html`, `public/offline.html`, the manifest in `vite.config.ts`). Pushes, off here,
  keep ID's name (`Business/Push/PushText.cs`). A new lead changes all of these.
- Proton's chats keep the usual limits: a long one is summarised rather than cut
  ([proton.md](proton.md#what-a-chat-remembers)), so the demo no longer sets a longer one of its own.
- Execution isn't shown. The client offers no way into it (`src/app/permissions/shownDomains.ts`), and Proton says it
  isn't available and opens nothing of it (`Proton:HiddenDomains`, [proton.md](proton.md#navigation-stage-4)). The
  domain itself, its data and its endpoints stay.
- Nor is a Design project's BOA tab: the same client file hides it with its permission, and Proton doesn't know of it
  (`Proton:HiddenPermissions`). The endpoints, the table and the permission stay.
- `GET /api/demo` answers `{ "enabled": true }`, with no sign-in, so the client shows its demo-only parts. With the
  switch off its controller isn't part of the app and the address answers like one that doesn't exist.
- `GET /api/demo/presentation` answers the lead's self-playing presentation, a JSON script kept with its files at
  `demo/presentation.json` under the uploads folder (`FileStorage:RootPath`), so it is loaded and reset with them;
  `404` when the lead has none. The sign-in page starts it (or Alt+Shift+P anywhere). Its shape is the client's
  `src/demo/presentation/script.ts`.
- The server's nginx sends `X-Robots-Tag: noindex, nofollow` on the system and the website
  (`deploy/nginx-demo.conf.example`; on a server of its own, Caddy does with `ROBOTS_TAG`).

The only outside services the demo uses are the AI ones, each with the demo's own key and spend limit: Anthropic for
Proton (with web search on, `PROTON_WEB_ENABLED`), OpenAI for Proton's voice, Exa and Lead Search's Anthropic key.

## Its settings

The demo server's `.env` starts from `deploy/.env.demo.example`, with its shared-server lines: `COMPOSE_FILE` names
`docker-compose.prod.yml`, `docker-compose.demo.yml` and `docker-compose.host-proxy.yml`, the local ports and
`PROXY_SUBNET` are set, and `WEBSITE_IMAGE` runs the lead's own website instead of the company's. The compose project is
still named `id-indetails`, so the containers are `id-indetails-*`. To run `docker compose` by hand there, load the
running tags first: `set -a; . ./deployed.env; set +a`.

## Deploying

In this repository, Actions → **Deploy** (`target` `demo`, the only one; `api_ref` `master`, `client_ref` `main`). It
builds the `handiz-system-api`, `handiz-system-migrations` and `handiz-system-client` images and deploys them through
this repository's `demo` environment (its own `DEPLOY_HOST`, `DEPLOY_USER` `handizsys`, `DEPLOY_SSH_KEY`,
`DEPLOY_KNOWN_HOSTS` and the variable `DEPLOY_PATH` `/opt/apps/handiz-system`). A rollback passes `api_tag` and
`client_tag` and builds nothing. The workflow copies the demo's own files too, and `deploy.sh` sees the demo by its `.env` (`COMPOSE_FILE`): it puts the
lead's clean copy back, migrates it, saves it again, and starts Mailpit and the reset container. The lead's website is
published by its own repository's **Publish** workflow (`bad-website`), into `WEBSITE_TAG`, always from commit
`1929e6b`: that is the version that reads this API's public website endpoints, while `bad-website`'s `main` reads a
separate API and breaks on the demo.

## Higgsfield

Unlike ID, the demo may make post media with Higgsfield (docs/social-media.md, "Made with Higgsfield"), so a pitch can
show it. It is off until the demo's `.env` switches it on with the demo's **own** key and a low cap:
`HIGGSFIELD_ENABLED=true`, `HIGGSFIELD_KEY_ID`, `HIGGSFIELD_KEY_SECRET`, `HIGGSFIELD_MONTHLY_CAP_USD` (20 in the
example), then a deploy. Higgsfield downloads the pictures it is sent from the demo itself, through the local store's
signed links: `docker-compose.demo.yml` sets `Social:Publishing:PublicBaseUrl` to `https://PUBLIC_DOMAIN` for them, and
the access code lets those links through. What it makes is put back with the rest at each reset, **and so is its
spending record**: the monthly cap starts again every night, so the real limit is the prepaid balance on the demo's
Higgsfield account. Keep that balance small.

## Access code

Anyone with the demo's link could otherwise sign in as a super admin and spend on Proton, so nothing answers until the
browser has entered the access code (`DemoAccessMiddleware`): every request gets `401 demo_access_required`. Open without
it: `/health`, `/api/health`, `GET /api/demo`, the code's own endpoints, the company's name and logo
(`/api/company/branding`, `/logo`, `/sign-in-picture`, `/background-mark`) for the access page, the lead's website (`/api/public/website/`),
and downloads through the local file store's signed links (`GET /api/content-store/objects/{token}`), which Higgsfield
uses. Each such link is itself the permission (signed, for one file, until it ends); uploads stay behind the code.

- `POST /api/demo/access` `{ "code" }` (the `auth` rate limit): right, it sets the `idi_demo_access` cookie (HttpOnly,
  Secure, SameSite=Strict, the whole site) for `Demo:AccessDays` (30); wrong, `401 demo_access_code_wrong`. Case, spaces
  and dashes don't matter. The cookie is an HMAC (the JWT signing key) over its end and the code in force, so when the
  code changes, every old cookie stops working; nothing is stored per browser.
- `GET /api/demo` says `access: true` once the cookie is valid. `GET /api/demo/access/check` answers 204 or 401, for the proxy in front.
- The code is `Demo:AccessCode` (`DEMO_ACCESS_CODE` in the server's `.env`, at least 12 characters; the API refuses to
  start without it), and nothing else: there is no "forgot the code". To change it, edit the `.env` and deploy; every
  browser then has to enter the new one. Read it on the server with `grep DEMO_ACCESS_CODE= .env`.
- Mailpit's inbox is at `/mail`, behind the same cookie (nginx's `auth_request` on `/api/demo/access/check`,
  `deploy/nginx-demo.conf.example`; `deploy/caddy-demo/mail.caddy` on a server with Caddy), so the demo's emails can be
  shown in a pitch.

## Sign in as

The development sign-in (`/api/dev/*`, `DevSignInController`) is part of the app in Development and on the demo server,
behind the access code: the sign-in page's picker signs in as any account of the lead's data without its password.

## Reset

The `demo-reset` container (`deploy/demo-reset.sh`, the `mysql` image) holds the schema owner's password and the lead's
clean copy (`demo_clean`: `db.sql`, `files/`, `portal-content/`). It puts the database and both folders back:

- on **Reset demo** (the sign-in page, beside "Sign in as"): `POST /api/demo/reset` (the `demo` rate limit) leaves
  `reset.request` in `Demo:StatePath`; the container takes it within two seconds and writes `reset.status`
  (`running`, then `done` or `failed`), which `GET /api/demo/reset` reads (`idle`, `queued`, `running`, `done`,
  `failed`). The sessions are put back with the data, so everyone is signed out; the client signs out and reloads.
- every night at `DEMO_RESET_HOUR_UTC` (01, 3 or 4 AM in Beirut), by the same code;
- on every deployment (`deploy.sh`): the clean copy is put back, migrated, and saved as the clean copy again, so a reset
  never brings back an old schema.

## Demo data

`deploy/demo-seed/` fills the live demo so every page has something to show and Proton has something to work on:
December's hours with clearly different loads, the company area (running costs, holidays, working weeks, time off,
excused hours, salary advances, budgets), Proton's own data (company facts, follow-ups, memory, handed-out work),
social media (analytics history, boosts and their leads, website visits and enquiries, Higgsfield prompts and past
media), chats, meetings and comments, Talent (jobs and applicants with real CVs), Lead Search, the opportunity board
(twelve made-up opportunities in every stage, some late; the part `opportunities`, after `leads` and `social`), and real
Proton chats. Everyone with the access code sees the demo, so never put a real opportunity on its board.

The Opportunities, Lead Search, social analytics and website analytics pages say **Sample data** beside their title on the
demo (the client's `useDemo()`), so nobody takes their companies or figures for real ones.

```bash
node deploy/demo-seed/seed-demo.mjs            # every part, in order (or name parts: hours company proton ...)
node deploy/demo-seed/verify.mjs               # each page's own API call, with how much it returns
```

It runs from the owner's PC over `ssh handiz-demo`: through the demo's API as the lead's own people where an endpoint
exists (so the app's rules hold), and with SQL for history no endpoint can date back. The access code and the database
password are read on the server each time and never printed. Each step skips what is already there. Back the database
up first, and afterwards run `./demo-reset.sh save` (`docker compose run --rm demo-reset save`) so the nightly reset
keeps the new data. Its dates follow the day it runs: run it again in a later month for that month's hours. The board's
next steps fall due over the few weeks after that day, and are late once it has passed.

The demo's Facebook Page id in `docker-compose.demo.yml` (`100000000000077`) must stay the one in the lead's data, or
the API marks the lead's Page disconnected and makes an empty one.

## Loading a lead

A lead is prepared locally like the BAD demo: a database, its uploads (with its presentation at
`files/demo/presentation.json`) and its client portal's files. Then:

1. On the PC: `.\deploy\demo-export-lead.ps1 -Database bad_demo -FilesPath <...\App_Data\files> -PortalPath
   <...\App_Data\portal-content>` dumps the database from the local MySQL container (no database name, so it loads into
   the demo's) and copies the folders into `demo-lead\incoming`.
2. Copy `incoming` to `/opt/apps/handiz-system/incoming` on the demo server.
3. On the server: `./demo-load.sh` loads it, migrates it to the running version, saves it as the clean copy and
   restarts the API. Empty `incoming` afterwards. `demo-reset.sh` empties the database before restoring, so an older
   lead loads cleanly.

