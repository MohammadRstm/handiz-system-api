# CLAUDE.md — ID InDetails API

> **This is the Handiz system** (`handiz-system-api`), the demo app on `https://system.handiz.org`, forked from
> ID-Indetails-api on 14 Dec 2026. It deploys to the demo server only. How changes move between it and ID InDetails:
> [docs/upstream.md](docs/upstream.md). Everything below was written for ID and applies here unless that doc says otherwise.

Section 0 is what the project is and what to read first. Sections 1 to 10 are the development rules for all work on
this backend; when a rule conflicts with speed or convenience, the rule wins.

1. [Core principles and code style](#1-core-principles-and-code-style)
2. [Git](#2-git)
3. [Architecture and layers](#3-architecture-and-layers)
4. [Database changes need explicit approval](#4-database-changes-need-explicit-approval)
5. [Errors](#5-errors)
6. [Security](#6-security)
7. [Tests](#7-tests)
8. [Docs and API conventions](#8-docs-and-api-conventions)
9. [How to work a task](#9-how-to-work-a-task)
10. [Definition of done](#10-definition-of-done)

## 0. Start here: what this project is

Read this section first, in every new session, before planning or changing anything.

### The product

ID InDetails is a company of architectural engineers. This repository is the API of its internal system, codenamed
**Hourline**. Staff log hours, run projects and clients, and see the money. Clients follow their projects in a portal.
**Proton**, the AI assistant, answers questions, fills in forms and does what the person signed in may do: each change is
a card they answer with a yes, said or clicked. It never reads or writes anyone's pay; the one exception is the company's salary total in a cash forecast, shown only to holders of `salary:view`. It keeps a short memory file for each
super admin ([proton.md](docs/proton.md)). It never speaks first: when something needs a look it asks, with no
figures, and tells only on a yes. It keeps track of what each person promised, waits on or asked to be reminded of, in
their own words, and can make an everyday change at a time they confirm. It knows the work as well as the figures: what
meetings agreed (their notes, written by whoever set the meeting, the people in it or `meeting:manage`, and read by
everyone who sees it), daily logs with their photos and voice notes in words, and the files attached to work entries.

- **Domains** are the company's businesses, and almost everything belongs to one:
  - **Design** runs on logged hours: work entries and overtime, priced from each person's monthly salary.
  - **Execution** runs construction sites on BOQs and VOs (which set the price of the work), cost-only site expenses,
    weekly ground labour and site staff with daily logs. Payments and expenses are filed under company account labels,
    and the supervision the company takes from a site is recorded. **Pocket money** is money super admins set aside from Execution sites by hand and pay back, on request, to sites that run short.
  - **Website** is a third domain for the company's public website. Its staff are admins only.
  - **Social media** is a fourth domain, a service like Website: the company's posts on its platforms (Facebook and
    Instagram first). Its staff are admins only, and they hold Proton by default (the website's don't). By hand they
    only draft: nothing reaches a platform without `social:publish`. Through Proton, anyone who drafts can have posts
    given their times with no card, but none goes out until someone with `social:publish` approves it; the area's
    admins and the super admins are told and can move them back to drafts.
    **Ads** (decided 8 December 2026): super admins boost published posts for being seen, messages or leads
    (`social_ads:manage`, `social_leads:view`), held to a per-boost and a monthly cap. Ad spend is a company expense,
    the company overview's Advertising line, never a project's.
    **Plan with Proton** (10 December 2026): social admins and super admins (`social:publish`, `social:manage`,
    `proton:use`) pick campaigns and up to 31 days on the Calendar; Proton plans and schedules their posts in the
    background, one run at a time, with the cost shown first, and the posts wait for approval as ever.
  - **Talent** is a service domain like Website: job openings are written in Hourline and shown on the website's
    careers page, where anyone applies to a job or in general, with a CV kept in the content store. Its staff are
    admins only, with no Proton by default. Only a person moves an application on or tells someone they weren't
    selected; nothing rejects or emails anyone on its own.
- **The company area** sits above the domains: the overview, salaries, schedules, overhead, settings and permissions.
- **Roles** (`super_admin`, `admin`, `employee`) only supply *default* permissions. Endpoints check **permissions**,
  never roles. A domain the caller can't see reads as `404`. A fourth role, `staff` (support staff: cleaners, drivers),
  has no account at all: a fixed salary, advances and time off, managed by super admins ([employees.md](docs/employees.md)).

### The repositories

The checkouts sit under `C:\Users\masst\` on the laptop and `C:\Users\mohammadrstm\` on the desktop:

| Repo | Local checkout | What it is |
|---|---|---|
| API (this one) | `source\repos\ID-Indetails` (`master`) | ASP.NET Core .NET 10, EF Core + Pomelo MySQL 8.4 |
| Client | `Desktop\Ident-Internal-Management-System-client` (`main`) | React 19 + TypeScript + Vite. It has its own CLAUDE.md. |
| Website | `Desktop\id-indetails-website` (`master`) | The public website. It reads `/api/public/website/` only. It has its own CLAUDE.md. |
| Mobile app | `Desktop\ID-Indetails-mobile` (`main`) | The phone app (Expo + React Native), a client of this API. It has its own CLAUDE.md. |

Feature work usually touches the API and the client together: one `MR-<Topic>` branch and one PR in each.

### What to read before working on a feature

1. [docs/status.md](docs/status.md): what the API does today and what is still missing.
2. [docs/architecture.md](docs/architecture.md): where code lives. Then read the doc for the area you're touching:

| Area | Doc |
|---|---|
| Sign-in, invitations, tokens | [authentication.md](docs/authentication.md) |
| Permissions, roles, domain visibility | [authorization.md](docs/authorization.md) |
| Projects, status, pricing, payment history | [projects.md](docs/projects.md) |
| Design: work entries, meetings, work views, outside-scope hours | [design.md](docs/design.md) |
| Execution: BOQs and VOs, site expenses, labour, site staff, daily logs, pocket money, supervision taken, account figures | [execution.md](docs/execution.md) |
| Money: the finance calculator, dashboards, Financials, Financial Intelligence (a project's profitability and scenarios, a domain's risks and spending trends, the owner's thresholds) | [finance.md](docs/finance.md) |
| Invoices and payments | [billing.md](docs/billing.md) |
| Clients | [clients.md](docs/clients.md) |
| People, pay, hours | [employees.md](docs/employees.md), [me.md](docs/me.md), [time-off.md](docs/time-off.md) |
| Company settings, working time, overhead, account labels | [company.md](docs/company.md) |
| Client portal, project files, storage | [client-portal.md](docs/client-portal.md), [content-storage.md](docs/content-storage.md), [files.md](docs/files.md) |
| Chats, notifications, live updates, search | [messaging.md](docs/messaging.md), [notifications.md](docs/notifications.md), [search.md](docs/search.md) |
| PDFs (invoices, quotes, BOQs, reports) | [documents.md](docs/documents.md) |
| The public website and its dashboard | [website.md](docs/website.md) |
| Social media: the domain, its settings, the connection to Meta, what Meta allows | [social-media.md](docs/social-media.md) |
| Talent: job openings, the careers page, who applied and how long they're kept | [talent.md](docs/talent.md) |
| Proton, the assistant | [proton.md](docs/proton.md). The `proton-stage-*-plan.md` files are history. |
| Tables, migrations, seed data | [database.md](docs/database.md) |
| Local setup, deployment, the server | [local-development.md](docs/local-development.md), [deployment.md](docs/deployment.md), [server-setup.md](docs/server-setup.md) |
| The public demo server (`Demo:Enabled`, access code, reset, leads) | [demo.md](docs/demo.md), [demo-server-setup.md](docs/demo-server-setup.md) |
| Security | [security-runbook.md](docs/security-runbook.md), [security-audit.md](docs/security-audit.md) |
| Open questions and past rule decisions | [business-rules-review.md](docs/business-rules-review.md) |

3. Then the code of that area. Each area has the same layers:
   - `Controllers/<Area>Controller.cs`;
   - `Services/<Area>/{Abstraction,Implementation}`;
   - pure rules in `Business/<Area>/*Rules.cs`;
   - `Repositories/<Area>/{Abstraction,Implementation}`;
   - `Validators/<Area>`, `DTO/Request|Response/<Area>`, `Models/` with `Configuration/ModelConfig/`.

   The tests mirror it: `ID-Indetails.UnitTests/Business` and `ID-Indetails.IntegrationTests/Api/<Area>Tests.cs`.

### Business rules that are easy to get wrong

- **The API does every calculation.** The client never computes money, overtime or access.
- **Money:**
  - A Design project's revenue is typed in.
  - An Execution site's work price is set only by agreeing or withdrawing its client BOQ and VOs (agreed BOQ + agreed
    VOs); nobody types it in. Its revenue is work + supervision (work × rate, 10% by default), and TVA (11% by default on
    every client project) is on the work only, never on supervision. Completing the site freezes that amount. Site
    expenses are costs only: no client price, no markup.
  - Execution site cash profit (all time; Proton's `site_cash_profit`) = received − cost − money moved to the pocket +
    money paid by it. Pocket money moves profit, never what the client owes. A period's profit (Financials, the company
    overview; Proton's `period_cash_profit`) is received − the cost of the same days, without pocket money. Proton never
    mixes either with `agreed_profit`.
  - TVA sits on the net: revenue, profit and margin exclude it. Billing (invoices, BOQs, what the client owes or paid)
    is gross, and the client never sees TVA as its own line ([billing.md](docs/billing.md), "TVA").
  - **Profit floor:** a client project with an agreed amount can't have its profit lowered to zero or below. The change
    is refused (`profit_floor`) and kept as a blocked change, which only someone with `financial:view` can force
    through, once. Changes that raise profit always pass ([projects.md](docs/projects.md), "Profit floor").
  - **A pay change** that takes a running client project to zero profit is held (`pay_change_held`, blocked change
    `pay_change`): only super admins are told, with no amounts, and only they force or dismiss it, never on their own
    pay. A forced change stays the requester's, and the employee hears of it only when it lands.
  - Supervision taken (the company withdrawing its supervision fee) is not a cost. Cash in account = received − cost −
    supervision taken − moved to the pocket + paid by it. A payment's money is never edited; only its account label can
    change.
  - **Cost budgets** (optional): a project's cost budget is kept in versions (`project_budgets`, `project_budget_lines`),
    each with a reason, set with `financial:write` (Design) or `project:pricing_manage` (Execution). Each line's cost
    comes from the shared calculator (department labour, expenses, site expenses by category, ground labour), never a
    second formula. A department with a line in any version can't be deleted.
- **Pay:**
  - Everyone is paid a monthly salary: there is no hourly pay (removed 15 November 2026).
  - **Pay is per day.** Each working day someone is employed earns the salary in force that day × its paid minutes ÷
    the month's paid minutes, so a month is split at a pay change. Work, paid breaks, overtime and whole days off use
    their own day's rate; undated minutes (a shortfall, excuse minutes) use the month's blended rate.
  - **Pay changes** ask from when: today by default, any earlier day, closed months included, never a future one. A
    change dated D replaces every active entry from D onward (kept as superseded), so a mistake is fixed by a change
    dated on its day. A currency change starts on the 1st. Everything derived from pay is live and follows at once;
    only an advance's settled amount and write-off are stored. The form previews the effect first
    (`POST /api/employees/{id}/pay/preview`).
  - The break is a dated company setting. While it is above 0 it is paid but not logged (9–5 with a 60-minute break
    requires 7h and pays 8h). Since 19 November 2026 it is 60 again (it was 0 from 16 to 18 November, when the padded
    hour was trimmed from the 8-hour days), and the planned 0 from 1 December is dropped.
  - **The break goes to projects** (19 November 2026): a day with its required hours logged shares the whole break across
    its projects by the in-hours minutes worked on each, in whole minutes; a day logged in part shares that part (5 of 7
    hours, 5/7 of it), and the rest is a company cost, counted with paid leave. Projects show each contributor's break
    minutes (`breakMinutes`).
  - **The break counts in people's hours** (24 November 2026, from 1 December 2026, `WorkWeek.BreakCountsFrom`): a month expects each working day's whole span (8h on a 9–5, so 184h in a 23-day month); 7h logged inside the hours take the break, which is added to what they worked and carried by the day's projects; a full 9–5 logged inside the hours worked the break: 8h of normal work, no break and no overtime; 7h inside plus 1h after is the break taken and 1h of real overtime (9h counted). Time inside the hours is never overtime from then on. A short day counts the part of the break its projects carry, and the company covers the rest (counted as excused, so its shortfall is its required hours, as before); excused minutes bring their share of the break the same way. A whole missed day is short its 8h once, not 8h plus the break. Before 1 December the old rules stand (expected = required hours; time inside the hours past them is overtime).
  - The hourly rate of a day is its salary ÷ that month's scheduled paid hours.
  - From 1 November 2026 a salary's overtime is paid only past the month's threshold: max(the working time's
    `overtimeThresholdHours`, 184; the month's expected hours), counting every logged hour plus paid excuses (and,
    from 1 December 2026, the break taken each day). It is
    fixed whatever the joining date. The premium is a company cost, never put on projects.
    Employees see their overtime minutes as before; only Salaries shows what is paid ([company.md](docs/company.md),
    "The overtime threshold").
  - Fixed salaries: admins, super admins and Execution site staff are on a pure monthly salary and never log hours.
    Their pay is a company cost: the company overview takes it off the net profit, never a project.
  - Paid leave on Design (paid excuses and paid time off) is a company cost too, its own line in the company overview.
  - **Salary advances:** part of someone's pay handed over early, in their pay's currency. It changes when cash leaves,
    never what anyone earns, the hourly rate, project cost or the overview; only a written-off rest is a company
    expense, on its day. Anyone with pay asks; holders of `salary_advance:manage` (super admins) approve with the months
    it comes off, decline, or record one. At most a month's pay, one at a time. Each month takes its share, never more
    than its pay, and the rest moves on. A leaving month takes everything left, and settling takes only what is left
    after the current month ([company.md](docs/company.md), "Salary advances").
  - Project profit is agreed revenue - project costs; overhead counts only at company level.
- **Privacy:** employees never see their colleagues' hours or pay.
- **Site staff:** an Execution site needs no staff to be created; staff are put on it when it needs them, and can all be taken off again. Each one is an active Execution employee. Staff write daily logs (words, a voice note and up to 10 photos), which they can edit until midnight. With the company's `voice_transcripts` switch on (off by default), each voice note from the last week is sent to OpenAI and written out in words.
- **Project type and area** (decided 9 November 2026, not built yet): projects get two optional fields, a type (villa,
  apartment, commercial, interior, ...) and an area in m², set on the project form and editable any time. Financial
  Intelligence compares a project with past ones of the same type and size, and falls back to domain, price band and
  duration while they are empty.

### Changes that always come together

- **A new permission:**
  - `Constants/PermissionCodes.cs`;
  - `Constants/PermissionCatalog.cs`, which is the seed and the role defaults;
  - `Business/Auth/PermissionExplanations.cs`;
  - a migration for the seed;
  - the client's `P.*` codes and personas.
- **A new write endpoint:** an entry in `Proton/Actions/ProtonCoverage.cs`: `Action(...)` with its card in the same PR, or
  `Open`, `ReadOnly`, `Elsewhere` or `Own` with the reason it stays with a person. Nothing is left `Planned`
  (15 December 2026).
- **A new feature or a changed one:** besides its `ProtonCoverage` entry, Proton's read tool for it, a way to open its
  page, tab or window, and its wording in the tool descriptions and `Proton/Prompts`, or a note in
  [docs/proton.md](docs/proton.md) of what is left out and why.
- **Pinned counts.** Update these on purpose when they change:
  - the Proton coverage counts (`ID-Indetails.UnitTests/Proton/ProtonCoverageTests.cs`);
  - the permission count (`ID-Indetails.UnitTests/Business/PermissionExplanationsTests.cs`);
  - the table count (`ID-Indetails.UnitTests/Data/DatabaseModelTests.cs`).
- **A schema change:** see section 4. Ask first, then:
  - `dotnet ef migrations add <Name> --project ID-Indetails.api --output-dir Data/Migrations`;
  - write any backfill SQL into the migration itself;
  - never apply it to a database without being asked.

  Branches with migrations that build on each other are stacked (each off the previous one) and merged in order.
- **A response or request shape change:** the client regenerates `src/api/schema.d.ts` from the running API
  (`npm run api:types`).
- **Docs:** update the area's doc in `docs/` in the same PR.

### Working on the user's machines

- **Ask before running builds or tests.** The user works from two machines:
  - a laptop that shuts down under load;
  - a desktop that comfortably runs on several cores.

  Before the first build or test run in a session, ask whether to run on **one core at low priority** (the laptop) or normally (the desktop). Keep to the answer for the rest of the session.
- **On the laptop:** run one core at low priority, and other sessions may be running checks there too.
- **Integration tests need MySQL from `docker-compose.yml`.**
  - Always exclude the Proton evals: `--filter "<yours>&FullyQualifiedName!~ProtonEvalTests"`. They call a paid model.
  - Every test class shares one database, so never assert global totals; follow your own rows.
  - Run the classes you touched. CI runs the whole suite.
- **CI** (`.github/workflows/ci.yml`) builds Release with `-warnaserror`, then runs unit and integration tests and builds the Docker images.
- **Deploying** is by hand only (Actions → Deploy). Never start it unless asked.
- **Git:** never commit to `master`; use `MR-<Topic>` branches. Before renaming or moving a file, check the target doesn't exist: `git mv -f` silently overwrites it.

### Keeping this file current

This file is how every new session learns the project, so keep it true:
- **When your work changes something written here, propose an edit to this file.** That includes a rule, a workflow, a file or folder, a command, or a business rule.
- **When the user tells you a new rule or preference, also propose an edit** so later sessions follow it.
- **Ask the user's permission first, every time.** Show the exact change and wait for a yes. This applies above all to the rules sections. Never change this file on your own.

### Known quirks

- **Enums** are snake_case in JSON (`payment_voided`). A model binder (`Middlewares/SnakeCaseEnumBinder.cs`) makes query and route enums take the same spelling.
- **Rules are pure:** `Business/*Rules.cs` return a `RuleDenial`, and the service throws it.
- **Pocket money ledger:** `pocket_entries`, signed from the pocket's side (a contribution is positive, a payout negative), never edited. Its balance is the sum. Sites ask for money in `pocket_requests`, each decided once.
- **Chat members:** team chats work their members out live (team, domain admins, super admins) and store none. Custom chat groups (`custom_group`) store theirs in `conversation_members`, and a super admin is in one only when added. Their grey `group_event` lines never count as unread or push.
- **The phone's materials routes:** the phone app still records site expenses at `/api/projects/{id}/materials`, which
  the same controller serves alongside `/site-expenses` until the phone moves. Permissions keep their `material:*` codes,
  and stored activity, notification and blocked-change kinds keep their `material_*` names.
- **LBP expenses**, on a site or a Design project, need an exchange rate in force on their day (`exchange_rate_missing`),
  so no cost slips past profit and the profit floor. A daily feed (`ExchangeRateFeedJob`, ExchangeRate-API) adds today's
  LBP rate each morning unless the currency already has one from today, and skips a rate more than 10% from the last.
  Rates stay append-only, so a correction applies from tomorrow.
- **Proton's memory file:** one JSON file per holder of `proton_memory:use` (super admins by default), in `proton-memory`
  under `FileStorage:RootPath`, capped at 40 notes. It never holds pay, secrets or an order to skip confirmations.
- **Meta (social media):** Hourline publishes with one company access token set on the server (`Social:Meta`), never
  stored in the database or logged. Tests use `FakeMeta`; nothing in a test calls Meta.

---

## 1. Core principles and code style

Clear architecture, secure by default, explicit business rules, testable, maintainable, small focused changes. No
unnecessary dependency upgrades or architectural refactors, and no casual changes to existing behaviour. **When a
requirement, rule, existing behaviour or the architecture is unclear, ask before implementing**; never invent
requirements or silently pick behaviour that affects the system.

Code is written to be read and reviewed by a person:
- **Proportional:** build what the requirement needs. No speculative features, generic frameworks or layers "for later".
- **Reuse before adding:** extend existing services, repositories, endpoints and patterns rather than parallel ones.
- **Small and focused:** one responsibility per class and method; split a method once it stops being easy to follow.
- **Strict typing:** DTOs, records and enums, not dictionaries, `object` or magic strings. Nullable reference types
  stay on; fix warnings, never suppress them.
- **Names over comments.** Comment only non-trivial business logic, a security decision or a non-obvious constraint,
  never to restate the code.
- **No unrelated changes:** don't refactor, reformat or rename outside the task.

**Rate limiting:** a global limiter covers every endpoint (per user, else per IP; `Extensions/AuthServiceCollectionExtensions.cs`,
the `RateLimiting` section). Endpoints taking passwords or tokens, and heavy exports, also get a named policy from
`RateLimiting/RateLimitPolicies.cs` via `[EnableRateLimiting]`. Rejections are `429 too_many_requests`.

**Caching:** server-side only where it clearly pays (rarely changing data, expensive calculations read often):
`IMemoryCache`, short lifetime, dropped whenever the data changes. Never in a way that shows one user another's data
or keeps a revoked permission alive.

## 2. Git

- **Every added, edited, deleted or moved file is committed** as part of the change; nothing is left uncommitted.
- Each commit is one logical change, with a message saying **what changed and why**, e.g.
  `fix: hide internal exception details from API responses` plus a short body. Never "update", "fix", "misc".
- Never rewrite, squash or amend existing commits unless asked. Never commit to `master`: use `MR-<Topic>` branches.
- Before finishing, check `git status` and `git diff`, commit, and check `git status` again: nothing unintended left.

## 3. Architecture and layers

Request → middleware → controller → FluentValidation → service → business logic → repository → database. Don't bypass
a layer without a clear reason. **The actual project structure is the source of truth** (section 0 lists the folders
of an area): place new files by responsibility, don't create folders for one-off files, and discuss any major
structural change first.

- **Requests:** DTOs carry only what the operation needs and no logic. Never trust client values for identity, role,
  permission, domain, ownership, money or other security-sensitive properties.
- **Middleware:** cross-cutting HTTP concerns only (exception handling, authentication, trace IDs), never business logic.
- **Controllers** stay thin: receive, delegate validation, call a service, return the response. No business logic or
  calculations, no database access, no large workflows, no security decisions that belong to authorization or services.
- **FluentValidation** for input shape (required, lengths, formats, ranges, basic consistency). Rules that depend on
  state or need a business decision belong in the service/business layer ("a project can't be completed while … " is
  business logic; "name can't be empty" is validation).
- **Services** orchestrate a use case, enforce application rules and call repositories. Not dumping grounds; no HTTP or
  UI concerns.
- **Business logic** is explicit, deterministic where possible, testable, and free of HTTP, UI and database details.
  Money, profitability, permissions, status transitions, ownership and domain calculations are always done (or
  verified) on the server; never rely on the frontend, hidden controls or client-sent totals, owners, roles or
  permissions. Derive on the server whatever can be derived.
- **Repositories** do persistence only: queries, saves, EF Core specifics. No business decisions or workflows, and no
  abstractions for ceremony beyond the existing pattern.
- **Database:** EF Core entities, configurations, relationships, indexes and migrations stay organised as they are;
  database concerns don't leak into the rest of the app.

## 4. Database changes need explicit approval

> **Mandatory.** Never make a database, model or schema change without the user's explicit approval.

This covers adding, removing or renaming entities or columns; changing types, nullability, relationships, foreign keys,
indexes, constraints or stored enums; any EF model change that affects the schema; creating or applying migrations;
data migrations; persistent seed data.

Before any of it: say what change is needed and why, which tables it touches, the migration's impact and its risks,
then **ask and wait**. Only then implement. Generate or apply migrations only when authorised. **Never run
`dotnet ef database update`** (or any equivalent) unless asked, and never change the schema just to make the code easier.

## 5. Errors

- **One centralized exception-handling system** turns exceptions into responses; controllers never invent their own.
- **Unexpected errors** (infrastructure, null references, framework, unsafe external failures, configuration) return a
  safe generic server error. Never expose stack traces, SQL, connection strings, file paths, class or method names,
  framework messages, secrets or configuration values; the details go to the server log.
- **Business-rule errors** (invalid transition, wrong state, duplicate, a domain rule) may reach the client, but only
  explicitly client-safe messages.
- **Validation errors** carry enough structure for the client to fix the request.
- **One uniform error contract** for all of them: machine-readable code, safe message, validation details, trace ID,
  and extra metadata only when safe. The client never guesses an endpoint's error format.

## 6. Security

- **Authentication:** validate tokens through the configured system; identity comes from the authenticated context,
  never a request body; never expose access or refresh tokens unnecessarily.
- **Authorization** is always enforced by the backend and fails closed: identity, role, domain, permission and resource
  ownership. Hiding a button or route in React is never security.
- **Untrusted input:** IDs, user and business IDs, domains, roles, permissions, ownership, prices and money, statuses,
  file paths, URLs and calculated totals are all checked on the server.
- **Mass assignment:** never bind client DTOs straight onto sensitive entities; map allowed fields explicitly and keep
  server-controlled properties server-controlled.
- **Secrets:** never commit, hard-code or log passwords, JWT or token secrets, API keys, database or third-party
  credentials, or encryption keys; use the approved configuration and secret store. The repos are public.
- **Data exposure:** return only what the caller may see, through DTOs, never entities. Take extra care with personal,
  financial, administrative and cross-domain data, credentials, tokens and internal IDs or details.
- **Logging:** useful for diagnosis, never passwords, tokens, keys, secrets or unneeded personal data; unexpected
  exceptions are logged with enough detail.
- **Database:** EF Core or parameterised queries only, never SQL built from untrusted input; authorize before
  accessing; avoid needlessly broad queries.
- **File uploads:** check size and type; never trust the client's MIME type or file name; prevent path traversal; use
  generated storage identifiers; authorize every access so no domain or user reaches another's files.

## 7. Tests

Every feature comes with the tests it needs: unit tests for business rules, calculations, domain logic and edge cases
(money, authorization and domain calculations always); integration tests for anything crossing layers (authentication,
authorization, API contracts, database work, workflows, permission boundaries, exception handling).

- **Authorization:** test the allowed user *and* the denied one, and that one domain can't reach another's resources.
- **Bugs:** add a regression test that reproduces the failure, whenever practical.
- **Verify** with the build, unit and integration tests and analysers as appropriate (section 0 says how on the user's
  machines). **Never claim tests passed unless they were actually run.**

## 8. Docs and API conventions

- **Docs:** when behaviour changes in a way future developers or users need to know (endpoints, permissions, business
  rules, workflows, configuration, integrations, architecture, database), update the existing doc for that area in
  `docs/` in the same PR. Nothing for trivial internal changes, and no duplicate docs.
- **API conventions:** follow the existing ones for routes, HTTP methods, status codes, DTO names, request and response
  shapes, pagination, filtering, sorting, authentication, authorization and errors. Never a new convention for one
  endpoint, and never internal details in status messages or bodies.

## 9. How to work a task

1. **Inspect** the existing architecture, conventions, services, repositories, validation, error handling,
   authorization, tests and docs before touching anything.
2. **Scope:** the files to change or add, the behaviour affected, the tests and docs needed, and whether the database
   changes. If it does, **stop and ask** (section 4).
3. **Implement** the smallest appropriate change: no unrelated refactors, no dependency upgrades unless asked or truly
   required and approved.
4. **Test and document**, then **verify** with the build and tests.
5. **Review** `git diff` and `git status` for accidental, debug or temporary code, security issues, wrong error
   handling, missing tests or docs.
6. **Commit** every intended file with a what-and-why message, then check `git status` is clean.

Ask instead of guessing whenever a business rule is ambiguous, implementations would behave differently, the database
must change, authorization or security is unclear, existing behaviour conflicts with the request, a major
architectural or destructive decision is needed, or the API contract is unclear. A question beats the wrong behaviour.

## 10. Definition of done

Done means, where it applies: the architecture is followed and controllers are thin; the code is proportional
(section 1); stricter endpoints have a rate-limit policy and any cache is justified and invalidated; validation,
business logic and repositories stay in their layers; authorization is enforced on the server; errors go through the
central handler, leak nothing and use the uniform contract; tests and docs are updated; database changes were approved
and no migration was applied without it; build and tests were really run; the diff was reviewed and every intended
change is committed with a clear message, nothing left over.

**Priority when in doubt:** security, then correctness, then clear architecture, testability, maintainability, and
implementation speed last. Never trade correctness, security or consistency for speed: inspect, explain, and ask.
