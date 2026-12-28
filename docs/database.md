# Database

MySQL 8.4 (see [local-development.md](local-development.md)), accessed through EF Core 9 with the Pomelo provider. The context is `Data/IdIndetailsDbContext.cs`, entities are in `Models/`, and their table mappings are in `Configuration/ModelConfig/`.

EF Core 9 is supported until 10 November 2026, and Pomelo has no release for EF Core 10 yet. Until that changes, the API stays on the newest EF Core 9 patch and references the driver under Pomelo (MySqlConnector) directly, so the driver keeps getting its fixes. Moving to EF Core 10 through Microting's fork of Pomelo (`Microting.EntityFrameworkCore.MySql`) is the planned next step; it keeps the same driver and migration format.

> Any change to entities, configurations, seed data or migrations needs explicit approval first (CLAUDE.md §9). That includes applying a migration.

## Single company, two domains

This database serves **one company**. There is no tenant or company key on any table, and `company_settings` is constrained to a single row (`CHECK (id = 1)`).

The company has two business domains, **Design** and **Execution**. They are divisions, not tenants:

- Root tables carry a `domain_code`: `users`, `teams`, `clients`, `projects`, `conversations`, `activity_events`, `billing_settings`, `domain_settings`, `invoice_sequences`. Child tables inherit the domain through their parent.
- Super admins have no domain (`CHECK`: `role_code = 'super_admin'` exactly when `domain_code IS NULL`). They see both domains and the company layer.
- Company overhead, salaries and company settings belong to neither domain.
- `projects (client_id, domain_code)` references `clients (id, domain_code)`, so a project can never point at the other domain's client.

The database is the second line of defence. The API must still filter every query by the caller's domain.

## Conventions

| Area | Convention |
|---|---|
| Names | snake_case tables, columns and constraints (`EFCore.NamingConventions`). Check constraints are named `ck_<table>_<rule>`. |
| Keys | `BIGINT AUTO_INCREMENT` ids. Tiny fixed reference tables (`domains`, `roles`, `permissions`) use their code as the key. |
| Time | `DATETIME(3)` in **UTC** (`UtcDateTimeConverter` marks values read back as UTC). Calendar values (deadlines, pay effective dates, labour days) are `DATE`. The company time zone (`Asia/Beirut`) lives in `company_settings`. |
| Money | `DECIMAL(18,2)` by default. Rates are `(18,4)`, exchange rates `(18,6)`, quantities `(14,3)`. Every amount has a `CHAR(3)` currency next to it; currencies are never silently converted. |
| Enums | Stored as snake_case strings (`SnakeCaseEnumConverter`), each limited by a CHECK constraint. Open vocabularies (event kinds, expense categories, units) are plain strings validated by the API. |
| Text | `VARCHAR(255)` unless configured otherwise; long free text is `TEXT`; structured payloads are `JSON`. |
| Deleting | RESTRICT everywhere, except the eight composition children (contacts, invoice lines and deliveries, labour days, requirement assignees, overhead amounts, message mentions and attachments). Money is voided, business objects are archived or deactivated, work records are soft-deleted (`deleted_at`). |

## Tables

| Area | Tables |
|---|---|
| Identity and access | `domains`, `roles`, `permissions`, `role_permissions`, `user_permission_overrides`, `users`, `teams`, `employment_periods`, `user_pay_history`, `refresh_tokens`, `user_invitations`, `password_reset_tokens` |
| Clients | `clients`, `client_contacts` |
| Projects | `projects`, `project_payment_changes`, `project_requirements`, `requirement_assignees`, `project_meetings` (with general meetings, about no project), `meeting_attendees`, `project_expenses` (Design's), `blocked_changes`, `project_budgets` and `project_budget_lines` (cost budgets, in versions) |
| Design work | `work_entries`, `work_entry_comments`, `boa_entries` (a Design project's BOA rows for the client) |
| Execution site costs and pricing | `project_staff`, `site_logs`, `site_log_photos`, `pocket_entries`, `pocket_requests`, `site_expenses`, `supervision_withdrawals`, `labour_weeks`, `labour_week_days`, `project_labour_defaults`, `boqs`, `boq_lines`, `boq_deliveries`, `boq_sequences` |
| Billing (cash ledger) | `invoices`, `invoice_lines`, `invoice_deliveries`, `invoice_sequences`, `payments`, `billing_settings`, `exchange_rates` |
| Working time, hours ledger and time off | `working_time_policies`, `user_schedules`, `user_schedule_days`, `hour_excuses`, `hour_excuse_days`, `time_off_requests`, `company_holidays`, `company_holiday_days` |
| Salary advances | `salary_advances`, `salary_advance_repayments` |
| Company layer | `overhead_groups`, `overhead_items`, `overhead_amounts`, `one_off_expenses`, `company_cash_openings`, `company_cash_adjustments`, `account_labels`, `project_types` (the kinds of build a project can be; super admins edit the list), `company_settings`, `domain_settings` |

## Execution pricing

An Execution project has a **work price** (`projects.project_fee`, 0 until a BOQ is agreed), its **permits** (`projects.permits_price`, the agreed BOQs' permit lines, 0 until some are agreed), and a **supervision rate** (`projects.supervision_rate`, a fraction from 0 to 1, 10% by default). Design projects have none of them (`project_fee`, `permits_price` and `supervision_rate` are NULL). There is no material markup: the column went with the site expenses migration.

- **Site expenses** (`site_expenses`, formerly `project_materials`) are an Execution site's costs and nothing else: no client price, no markup. The cost is quantity × unit cost when both are known, otherwise the lump-sum `amount`; the generated `total` column holds whichever applies. Each has a `spent_on` day (the day it is dated by for exchange rates), a `category` (`materials`, `contractor`, `equipment`, `fees`, `other`; `materials` by default) and an optional `account_label_id` (an account label, which may be archived later and stays). `client_ref` is the phone's idempotency key.
- **Supervision taken** (`supervision_withdrawals`) is the company withdrawing part of a site's supervision fee from the project account: a positive `amount_usd` (check `ck_supervision_withdrawals_amount_positive`), `taken_on`, a note, who recorded it (`created_by_id`) and `created_at`; removed with `deleted_at`, never deleted. It is not a cost, so nothing in the finance calculator reads it ([execution.md](execution.md#supervision-taken)).
- **Agreed amount:** the work price plus supervision (`project_fee × supervision_rate`), plus the permits. TVA is on the work, never on supervision or permits. It is calculated live while the project is open. Finalising writes the frozen amount into `projects.revenue`.
- **Ground labour is never billed.** The price covers it.
- **BOQs** (`boqs`, `boq_lines`, `boq_deliveries`) price an Execution site's work: a kind (`internal`, `client`, `vo`), a status (`draft`, `agreed`), a number (`BQ-YYYY-NNN` or `VO-YYYY-NNN` from `boq_sequences`, keyed by prefix and year; null for internal drafts), an author, an adjustment and the stored `subtotal_usd` and `total_usd` (the work's) and `permits_usd` (the permit lines'), which `BoqRules` recomputes from the lines on every save. A line keeps its `nature` (`work` or `permit`, `work` for every line written before permits), exact quantity, waste rate (a fraction), unit and rate; the final quantity and the line total are calculated, not stored. A delivery keeps the BOQ's total when it was sent. Drafts are soft-deleted (`deleted_at`) so what was sent stays on record. Check constraints keep a number on every kind but internal, an internal draft never agreed, a reason on VOs only, `agreed_at` with the agreed status, and negative totals to VOs. Agreeing or withdrawing sets `projects.project_fee` and `projects.permits_price`, and `project_payment_changes` keeps both, new and previous (`permits`, `previous_permits`; null on Design rows and on rows from before permits). An internal draft also has `submitted_at` (null while private) and `submitted_lines` (mediumtext JSON: the lines as submitted or last kept, to compare later edits against; null when no copy was kept). Two checks: `ck_boqs_submitted_internal` (only an internal draft is submitted) and `ck_boqs_submitted_lines` (a copy only with `submitted_at`). See [execution.md](execution.md#boqs-and-variation-orders). Client statements are gone.

## Working time

- **The company working week** (days, start and end), the **break**, the **overtime multiplier** and the **overtime threshold** (`overtime_threshold_hours`: a salary's overtime is paid only past it, 0 is none) live in `working_time_policies`. Each row is dated, and the row in force on a day is the latest with `effective_from` on or before it. A change never rewrites past months. The seed row is Monday–Friday, 09:00–17:00, a 60-minute break and a 1× multiplier.
- **The break is paid.** It only reduces the hours required on a day longer than 6 hours, never pay: a 9–5 day requires 7 hours and pays 8. From 1 December 2026 the company week's break is 0, so the whole 8-hour day is required and logged; the rows before keep their 60-minute break.
- **Personal schedules** (`user_schedules` with their `user_schedule_days`) override the company days and hours for one person from a date onward. A weekday with no row is a day off, and a row with `follows_default` returns the person to the company week.
- **Excuses** (`hour_excuses`) cover minutes, specific days or a whole month in a person's hours ledger. They are paid unless `is_paid` is false.
- **Time off** (`time_off_requests`, 9 Nov 2026) holds a Design employee's request for whole days off ([time-off.md](time-off.md)): the first and last day, the reason (500 characters), a `status` (`pending`, `approved`, `declined`, `withdrawn`, `expired`, `cancelled`, `rejected`, `ended`), `is_paid` (null until approved), who decided and when, and, once rejected or cut short, the first day no longer off (`ended_on`) with who and why. Its taken days are not stored: they are worked out from the row and read as day excuses by pay.
| Activity, messaging, files | `activity_events`, `notifications` (kept a week), `notification_sent_keys` (who was sent each once-only notification), `conversations` (a `dm`, a team's `group`, the one `announcements` row, which the `Announcements` migration inserts, or a `custom_group` with a name and an optional photo), `conversation_members` (who is in each custom group), `messages`, `message_mentions`, `message_attachments`, `conversation_reads` (each person's read and received markers), `message_reads` (when each person read each announcement), `files`, `user_board_layouts` |
| Phone app | `user_devices`, `user_notification_settings`, `user_notification_mutes` |
| Social media | `social_settings` (one row at most), `social_accounts` (the Facebook Page and Instagram account found by the connection check; never a token), `social_uploads` (files on their way to the library), `social_assets` (the library's pictures and videos; their bytes live in the content store), `social_posts` with `social_post_media` (its pictures in order) and `social_post_targets` (each place it goes, and how that went), `social_renders` (a post's picture or video made ready for a shape), `social_campaigns` (a named run of posts about a project), `social_published_items` (everything that went out on an account, made in Hourline or not: what post figures hang from), `social_post_metrics` and `social_account_metrics` (the platforms' figures, one reading a day), `social_account_breakdowns`, `social_audience_snapshots` and `social_follower_hours` (an account's figures split, who its audience is, and when its followers are online), `social_ad_breakdowns` (a campaign's day split one way), `social_metric_checks` (which figures the platforms give Hourline, as of the last check), `social_ad_campaigns` (the ad account's campaigns, boosted from Hourline or made in Ads Manager, with the Meta ids each boost step made), `social_ad_metrics` (each campaign's spend and results a day: a company expense), `social_leads` (who filled in the Page's forms; personal data), `social_plan_runs` with `social_plan_run_campaigns` ("Plan with Proton" runs, and how each campaign went), `social_generations` (what Higgsfield is asked to make from library pictures, and what it cost), `social_prompts` (prompts people saved for Higgsfield, one recipe each), `social_generation_caps` (Higgsfield's monthly cap, kept in versions), `social_link_visits` (the website visits its tagged links brought, by day), `website_enquiries` (the contact form's messages, with the link each arrived by) |
| Research services | `research_costs` (what each paid call to a provider cost), `research_sources` (sites that may not be read or quoted) ([research.md](research.md)) |
| Lead Search | `lead_search_settings` (one row), `lead_objectives`, `lead_search_runs`, `leads` with `lead_evidence` (its quotes) and `lead_hits` (what found it) ([lead-search.md](lead-search.md#data)) |
| Opportunities | `opportunities` (the work the company is trying to win, with its contact) and `opportunity_events` (its history, only added to) ([lead-search.md](lead-search.md#opportunities)) |
| Talent | `job_positions` (a job opening: draft, open or closed, its page address, optional pay, its revision), `job_requirements` (its must-haves and nice-to-haves, in order), `applicants` (a person who applied, one per email) and `job_applications` (one per job, or one for the general pool, with the CV's key in the content store, the answers, the agreement to the privacy notice and the status). How long a person is kept is worked out from their jobs, never stored ([talent.md](talent.md#how-long-people-are-kept)) |

## Accounts and sign-in

There is no self-signup.

1. **The first super admin** is created by a developer-only command-line tool with a generated password that is emailed to them. `users.must_change_password` forces a new password at first sign-in.
2. **Everyone else is invited.** The inviter creates a `users` row with `status = 'invited'` and sets email, role, domain, team, position and pay (`user_pay_history`). A `user_invitations` row holds the hash of a one-time, expiring signup token.
3. **Accepting** the invitation sets first name, last name, phone and password, and makes the user `active`. `CHECK`: an active user always has a password hash and a name.
4. **Employment** is kept as dated periods in `employment_periods` (`started_on`, `ended_on` the last working day, empty while it lasts; unique per person and start). Accepting the invitation starts the first; **deactivating** sets `status = 'deactivated'` and `users.deactivated_at` and ends the period; reactivating clears `deactivated_at` and either continues the period or starts a new one (see [employees.md](employees.md#deactivating-and-reactivating)). Salaries, the hours ledger and project pay follow the periods.

Who may invite whom is decided by permissions (`employee:invite`, `employee:invite_super_admin`) and enforced by the API, not the schema. See [authorization.md](authorization.md). Tokens (refresh, invitation, password reset) are stored only as unique hashes.

Client portal accounts are separate tables (`portal_accounts`, `portal_project_access`, `portal_invitations`,
`portal_refresh_tokens`, `portal_password_reset_tokens`). A Design project's files are in `portal_uploads`,
`portal_files` and `portal_items` (`for_client` marks the ones chosen for the client), with the team's comments in
`project_file_comments` and the client portal's hero images (draft and published lists) in `portal_hero_images`; the
bytes live in the content store, never in MySQL or on the server's disk. See [client-portal.md](client-portal.md).

## Rules the database enforces

- A super admin has no domain; everyone else has exactly one.
- A permission override is a grant or a revoke, at most one per user and permission.
- An active user has a password and a name.
- Internal projects have no client and zero revenue; revenue is never negative; progress is 0–100.
- Execution projects are always client work and always have a work price; Design projects have none (`ck_projects_execution_money_fields`).
- A project code (`projects.project_code`, such as ID26Q4001) is used once per domain (`ix_projects_domain_code_project_code`); the building code (`projects.building_code`) is not unique. Their form is checked by the API, not the database ([projects.md](projects.md#project-codes)).
- A supervision rate is a fraction from 0 to 1.
- A site expense has either quantity and unit cost or a lump-sum amount, and one of the five categories.
- No labour day falls on a Sunday.
- At most one live (not voided) initial payment per project.
- A BOQ's number is unique; a line is part of its BOQ and goes with it.
- Working-time policies have valid hours (0–1440, start before end), at least one working day, and a break shorter than the day; one policy per effective date. Personal schedule days are single spans within a day, one change per person per date.
- An excuse belongs to a month (first day of the month) and carries minutes exactly when it is a "minutes" excuse.
- A time off request ends on or after its first day. It has `is_paid` exactly when its status is approved, rejected or ended, and `ended_on` exactly when it is rejected or ended (never after its last day). The person and whoever decided or ended it can't be deleted (RESTRICT).
- A time off request ends on or after its first day. It has `is_paid` exactly when its status is approved, rejected or ended, and `ended_on` exactly when it is rejected or ended (never after its last day). Its person and who decided or ended it can't be deleted (RESTRICT).
- A project's client belongs to the same domain.
- A work entry ends after it starts; a meeting ends after it starts.
- Pay, labour defaults, overhead amounts and exchange rates are dated: one row per effective date.
- One labour report per project per week, and the week starts on a Monday.
- An invoice has a number exactly when it has been issued, and an issued invoice has a due date. Invoice numbers are unique.
- Payment amounts, exchange rates and USD amounts are positive.
- A conversation is either a DM between two distinct users (stored low id first, one row per pair) or a team group chat (one per team).
- A notification digest key is unique per recipient.
- A refresh token is the website's or the phone app's, and its revoke reason is one of the four known.
- A push token belongs to one device; quiet hours are both set or both empty, each a minute of the day; a category is muted once per person.
- A site expense's client reference is unique per person who added it.
- A salary advance has a status (pending, approved, declined, withdrawn or cancelled), an amount (and an asked amount) above zero, and a day given (`given_on`) exactly when it is approved or cancelled. It is settled (`settled_kind` cash or written_off, with the amount above zero and the day) all or nothing, and only when approved. Its person and everyone who asked, decided, cancelled or settled it can't be deleted (RESTRICT). Its repayment months go with it (the one cascade): each is the first day of a month, once per advance, with an amount above zero.
- A payment's and a site expense's account label must be an `account_labels` row (a label that is used can't be deleted); supervision taken is more than zero and belongs to a site.
- `company_settings` has exactly one possible row.

## Derived, never stored

These are calculated by the API from the tables above, so they can never drift:

- Invoice status and balances
- Project cost, profit and margin (`Business/Finance/ProjectFinance.cs`, see [projects.md](projects.md))
- Revenue recognised
- Overtime
- Salaries owed
- Status and progress at a past moment (from `activity_events`)
- Group chat membership
- Unread counts

Also derived: required hours per day, overtime (outside a person's hours, on days off, and beyond the day's required hours), the monthly hours ledger (expected, short, made up, flagged), paid breaks, shortfall deductions, project pay, and in Execution the agreed amount, what is owed or paid ahead, and cash and expected profit.

These are computed **by MySQL** as stored generated columns:
- `work_entries.duration_minutes`
- `site_expenses.total`
- `labour_week_days.cost` (a week reported as one sum keeps it in `labour_weeks.lump_sum` and has no days)
- `payments.initial_for_project_id`, which backs the one-live-initial-payment rule

One value is a deliberate cache: `projects.progress_pct` (done ÷ total requirements). It is updated in the same transaction as every requirement change, which also writes a `progress_set` event.

## Seed data

The initial migration seeds:
- **`domains`:** `design` and `execution` (`website`, `social`, `leads` and `talent`, the services, came with their own migrations).
- **`roles`:** `super_admin`, `admin` and `employee`.
- **`permissions` and `role_permissions`:** from `Constants/PermissionCatalog.cs`.

`user_permission_overrides` holds individual people's differences from their role defaults (see [authorization.md](authorization.md)). The `UserPermissionOverrides` migration adds it, with the `permission:manage` and `employee:invite_super_admin` permissions. The `CompanyPermissions` migration adds `overhead_category:manage`, `session:manage` and `employee:change_email`, held by super admins, for what used to be theirs alone: expense categories, ending sessions and sign-in addresses.

Permission and role strings match the React client's `config/permissions.ts` and `config/roles.ts`.

The `ExecutionPricingAndWorkingTime` migration adds the default working-time policy row.

The `TeamsAndTeamPermission` migration seeds the starting teams of each domain (`Constants/TeamSeed.cs`) and the `team:manage` permission.

The `ExchangeRatePermission` migration seeds the `exchange_rate:manage` permission, held only by super admins.

The `MeetingCreatePermission` migration seeds the Design `meeting:create` permission (set meetings, and move or remove your own), held by every role.

The `MaterialMarkupEventPayload` migration only moves data: existing `material_markup_set` events get their markup in the payload (`markup`, `prevMarkup`) and empty amount columns. Each project's latest event takes the project's current markup, which is exact; older events and every `prevMarkup` keep the 2-decimal value they were saved with (12.5% stays 0.13), since the exact one was never stored. Markups are gone since (see `SiteExpenses` below); these events stay as history.

The `EmploymentPeriods` migration adds `employment_periods` and gives everyone who has worked here one period, from their joining day to the day their account was deactivated (from UTC timestamps, so a date can be a day off near midnight; nothing was in production). Someone deactivated with no known date gets none and stays out of salaries, as before.

The `CompanyAddressAndWebsite` migration adds the optional `address` and `website` columns to `company_settings`, for the letterhead of invoices, quotes and BOQs.

The `DropProjectMembers` migration drops `project_members` and `disciplines`. Nothing used them, and projects have no member list: anyone in the domain may work on any project (30 Sep 2026).

The `InvoiceSchedule` migration adds three nullable columns to `invoices` for Auto invoice ([billing.md](billing.md#auto-invoice)): `send_on` (indexed, for the hourly run), `send_to` and `scheduled_by_id` (a user), and a check that only a draft has a `send_on` (2 Oct 2026).

The `InvoiceReminders` migration adds the reminder settings to `billing_settings` (`reminders_enabled`, off, and `reminder_first_after_days`, `reminder_every_days`, `reminder_max`, which existing rows get as 1, 7 and 3, with a range check), and `is_reminder` to `invoice_deliveries` ([billing.md](billing.md#reminders-of-overdue-invoices)) (2 Oct 2026).

The phone app's migrations (8 Oct 2026), all additive:

- `MobileSessions` adds `client` (`web` or `mobile`; existing rows become `web`), `session_id` (indexed) and `revoke_reason` to `refresh_tokens` ([authentication.md](authentication.md#mobile-sessions)). Existing rows keep no session and no reason.
- `UserDevices` adds `user_devices`: a phone's push token (unique), its provider (`expo`), platform (`ios` or `android`), app version and the session it belongs to ([me.md](me.md#my-devices)).
- `NotificationSettings` adds `user_notification_settings` (one row per person, quiet hours in minutes after midnight, company time) and `user_notification_mutes` (one row per person and muted category). No row means the defaults ([me.md](me.md#my-notification-settings)).
- `MaterialClientRef` adds `project_materials.client_ref` (now `site_expenses.client_ref`) with a unique index on (`added_by_id`, `client_ref`), so a batch the phone sends twice adds each expense once ([execution.md](execution.md#site-expenses)). Existing rows stay `NULL`, which the index allows any number of.

The `SiteExpenses` migration (29 Oct 2026, phase 3 of the BOQ rework, rules in [execution.md](execution.md)) turns the materials into cost-only site expenses:

- `project_materials` becomes `site_expenses`: a new table is made and filled from the old one (the rows keep their ids, which activity events point at), then the old one is dropped. It gains `spent_on` (required; each row gets the day it was added in the company time zone, read from `company_settings`, or in UTC where the server has no time zone tables), `category` (default `materials`, with a check constraint) and `account_label_id` (a foreign key to `account_labels`), and loses `client_price`.
- `projects.material_markup` and its range check are dropped, and `ck_projects_execution_money_fields` is rewritten without it (an Execution project has a work price, a Design project has none).
- An Execution site's `project_expenses` rows (an amount above zero) move into `site_expenses` and are deleted from `project_expenses`: label to `name`, `created_at` and `created_by_id` to `added_at` and `added_by_id` (the project's owner where none), the category folded in (contractor stays; assets and hardware become equipment; services and software become fees; travel and anything else become other).
- `project_payment_changes.material_markup` and `previous_material_markup` stay as history and are no longer written.
- Activity kinds and notification kinds keep their stored `material_*` names, so there is no data change to them. `Down` makes the materials table again (a material's client price comes back empty) and turns every other site expense into a project expense of its site.

The `AccountFigures` migration (29 Oct 2026, phase 4 of the BOQ rework, rules in [execution.md](execution.md)) is additive:

- `payments.account_label_id` (optional, a foreign key to `account_labels`, indexed): the label a payment is filed under ([billing.md](billing.md#payments)). Existing payments have none.
- The `supervision_withdrawals` table (id, `project_id`, `amount_usd` decimal(14,2), `taken_on` date, `note` varchar(500), `created_by_id`, `created_at`, `deleted_at`), with foreign keys to `projects` and `users` (both RESTRICT) and the positive-amount check.
- No data changes. `Down` drops the foreign key, the table, the index and the column.

The `DesignVos` migration (4 Nov 2026) adds `design_vos` (a Design project's variation orders: number, title, status, split, total and TVA, the outside-scope hours it shows, who made, sent, applied or cancelled it), `design_vo_lines` and `design_vo_allocations` (each department's part), and the `design_vo` kind of blocked change. Its numbers use Design's own `DVO` series in `boq_sequences` ([projects.md](projects.md#design-variation-orders)).

The `ProjectDepartments` migration (4 Nov 2026) adds `project_departments` (a Design project's departments and their shares, adding up to 1) and `project_department_share_changes` (the history of the split, before and after as JSON, with the reason), `work_entries.team_id` (the logger's department when the hours were logged, filled in for existing hours from each person's team now), and the `work_entry_department` kind of blocked change ([projects.md](projects.md#departments)).

The `DepartmentsBase` migration (4 Nov 2026) drops `quotes`, `quote_deliveries` and `quote_sequences` (Design has no quotes any more), deletes the `quote_due` notifications, and seeds the `financial:write` permission, limited to Design and held by super admins: setting a Design project's price, and later its departments' shares and variation orders.

The `WebsiteAnalyticsPermission` migration seeds the `website_analytics:view` permission, limited to the website: super admins and the website's own staff hold it ([website.md](website.md#analytics)) (20 Oct 2026).

The `TimeOff` migration (9 Nov 2026) adds `time_off_requests` ([time-off.md](time-off.md)) with its checks (`ck_time_off_requests_days`, `_status`, `_is_paid`, `_ended_on`), foreign keys (RESTRICT) to the person, whoever decided and whoever ended it, and indexes on `(user_id, status, first_day)` and `(status, first_day)`. It seeds the `time_off:request` permission (limited to Design, held by employees) and the `time_off:decide` permission (held by super admins). `Down` drops the table and deletes both permissions and their role rows. The model now has 102 tables.

The `BoqAuthors` migration (10 Nov 2026) adds `boqs.submitted_at` (datetime(3), null) and `boqs.submitted_lines` (mediumtext, null) with the checks `ck_boqs_submitted_internal` and `ck_boqs_submitted_lines`, and makes `boq:create` a company permission (`permissions.domain_code` NULL, with the new description). Data change: every existing internal draft gets `submitted_at = created_at` and no copy of its lines, so it counts as submitted and nothing disappears for those who managed pricing. `Down` drops the checks and columns and sets the permission back to Execution.

The `ProjectBudgets` migration (11 Nov 2026) adds a project's cost budget, in versions ([projects.md](projects.md#cost-budget)):

- `project_budgets` (id, `project_id`, `version` int, `effective_from` date, `reason` varchar(500), `set_by_id`, `set_at`), unique on `(project_id, version)`, with foreign keys to `projects` (CASCADE: a project deleted by mistake takes its budget with it) and to `users` (RESTRICT).
- `project_budget_lines` (id, `budget_id`, `team_id` bigint null, `category` varchar(40) null, `amount_usd` decimal(18,2)), unique on `(budget_id, team_id)` and on `(budget_id, category)`, with foreign keys to `project_budgets` (CASCADE) and `teams` (RESTRICT), and the checks `ck_project_budget_lines_amount_non_negative` (`amount_usd >= 0`) and `ck_project_budget_lines_one_key` (exactly one of `team_id` and `category`).
- No data changes. `Down` drops both tables.

The `OneOffExpenses` migration (11 Nov 2026) adds `one_off_expenses` ([company.md](company.md#one-off-expenses)): `name` (150), `group_id` (a foreign key to `overhead_groups`, RESTRICT), `currency`, `amount` (`decimal(18,2)`, checked above zero by `ck_one_off_expenses_amount_positive`), `spent_on` (a date, indexed), `created_at`, `created_by_id` (a foreign key to `users`, RESTRICT) and `updated_at`. It creates the table only: no existing table or data changes. `Down` drops it. The model now has 103 tables.

The `SiteLogVoiceNotes` migration (11 Nov 2026) adds `site_logs.voice_file_id` (bigint, null) with `ix_site_logs_voice_file_id` and the foreign key `fk_site_logs_files_voice_file_id` to `files` (RESTRICT), the way `work_entries.attachment_file_id` points to its file: a daily log's voice note ([execution.md](execution.md#site-staff-and-daily-logs)). Existing logs keep NULL, and `body` stays NOT NULL (empty for a voice-only log). No data change; `Down` drops the foreign key, the index and the column.

The `SalaryAdvances` migration (13 Nov 2026) is additive ([company.md](company.md#salary-advances)). It adds two tables and seeds one permission; no existing table or row changes, and there is no backfill:
- `salary_advances`: the person (`user_id`), `amount` and `asked_amount` (`decimal(18,2)`; null when a super admin recorded it directly), `currency`, `status`, `reason`, who created it and when, `decided_at`, `decided_by_id` and `decision_note`, `given_on`, `cancelled_at` and `cancelled_by_id`, and the settlement (`settled_kind`, `settled_amount`, `settled_on`, `settled_by_id`, `settlement_note`). The checks are `ck_salary_advances_status`, `_settled_kind`, `_amount_positive`, `_given_on` and `_settled`; every user column is a foreign key (RESTRICT). Indexed on (`user_id`, `status`) and (`status`, `created_at`).
- `salary_advance_repayments`: `advance_id` (cascade), `month` and `amount`, one row per month an advance plans to take from, with `ck_salary_advance_repayments_month` (the first day of a month) and `_amount_positive`, and a unique index on (`advance_id`, `month`). What each month actually took is never stored: it is worked out from Salaries.
- The `salary_advance:manage` permission, held by super admins.
- `Down` drops both tables and the permission.

The `RemovePayBasis` migration (15 Nov 2026) removes hourly pay ([employees.md](employees.md#pay)). It first turns each `user_pay_history` row with `basis = 'hourly'` into a monthly one: the amount stays as it is and `overtime_rate` becomes `ROUND(amount / 184, 2)`, the rate a salary is given. Monthly rows aren't touched: amount, currency, overtime rate and `effective_from` stay exactly as they were. It then drops `ck_user_pay_history_basis` and the `basis` column. `Down` adds the column back as `'monthly'` for every row, with its check; the hourly rows can't come back.

The `SupersededPayEntries` migration (15 Nov 2026) lets a pay change correct what follows it ([employees.md](employees.md#pay)). It adds to `user_pay_history`: `superseded_at` (datetime(3), null) and `superseded_by_id` (a foreign key to `users`, null, with `ix_user_pay_history_superseded_by_id`), with `ck_user_pay_history_superseded` (both set or both empty), and the stored generated column `active_effective_from` (`effective_from` while active, NULL once superseded). The unique index on (`user_id`, `effective_from`) becomes `ix_user_pay_history_user_id_active_effective_from` on (`user_id`, `active_effective_from`); the new index is made first, so `user_id`'s foreign key always has one. No data changes: every row stays active. `Down` deletes the superseded rows (only active ones fit the old index) and restores the old index.

The `PayChangeHolds` migration (15 Nov 2026) adds `pay_change` to `ck_blocked_changes_kind`, for a pay change held at the profit floor ([projects.md](projects.md), "Profit floor"). Nothing else changes: the person, the request, the projects and the pay version live in the blocked change's payload. `Down` deletes the held pay changes and restores the check.

The `ProjectColors` migration (17 Nov 2026) only moves data: every project without a colour (`projects.tint` null or empty) gets one of the palette ([projects.md](projects.md#colours)), the active and on-hold projects first, in turn, so the first sixteen differ. Colours already set are kept, and no column changes. `Down` leaves the colours, since they can't be told from colours people chose afterwards.

The `ProjectPalette` migration (18 Nov 2026) only moves data: every project gets a colour of the new thirty-colour palette ([projects.md](projects.md#colours)), replacing the sixteen colours and any picked on the old colour wheel. Each business on its own, its active and on-hold projects first, oldest first, so up to thirty differ; the palette is walked seven at a time so neighbours differ a lot. No column changes; `Down` keeps the new colours.

The `TimeOffHours` migration (26 Nov 2026) adds `work_entries.time_off_overtime` (tinyint(1), not null, default 0): hours on a day of time off that a super admin approved as overtime, every minute of them overtime ([time-off.md](time-off.md), "Hours and time off"). Every existing entry is 0. It also adds `work_entry_time_off` to `ck_blocked_changes_kind`, for hours waiting for that approval. `Down` deletes those blocked changes, restores the check and drops the column.

The `Boa` migration (30 Nov 2026) adds `boa_entries`: a Design project's BOA, one row per day (`date`, `receipts`, `submissions`, `minutes`, `client_comments`, each up to 4000 characters, and `outside_scope`), with who added and last changed it ([design.md](design.md#boa)). It inserts the `boa:manage` permission (Design) and grants it to super admins. `Down` removes people's grants and revokes of it, drops the table and deletes the permission.

The `BreakStaysInDecember` migration (1 Dec 2026) deletes the company week with no break from 1 December 2026 that `OvertimeThreshold` put in, a decision the owner took back on 19 November: the paid break stays 60 minutes. Production had the row deleted then, so it changes nothing there; development and new databases lose it. Only the seeded row (no `created_by_id`) goes. `Down` does nothing.

The `ManualProgress` migration (1 Dec 2026) adds `projects.progress_set_at` (datetime(3)) and `progress_set_by_id` (bigint, FK to `users`), both null: a project's progress set by hand, when and by whom ([projects.md](projects.md#progress)). Every existing project follows its requirements, as before. `Down` drops them.

The `CompanyHolidays` migration (2 Dec 2026) adds `company_holidays` (`name` (100), `created_at`, `created_by_id`, a foreign key to `users`, RESTRICT) and `company_holiday_days` (`holiday_id`, a foreign key to its holiday that cascades, and `day`, a date with a unique index, so a day belongs to one holiday at most) ([company.md](company.md#company-holidays)). It creates the tables only: no existing table or data changes, and holidays given before as hand excuses stay as they were. `Down` drops both. The model now has 114 tables.

The `SocialDomain` migration (3 Dec 2026) is additive ([social-media.md](social-media.md)): no existing table or row changes.
- The `social` row in `domains` ("Social media"), a service like `website`.
- The permissions `social:view`, `social:manage` and `social:publish`, limited to `social`: super admins hold all three, admins `social:view` and `social:manage` (which only social media's own admins get by default).
- `social_settings`: `id` (checked to be 1, so one row at most), `keep_originals`, `retention_days` (checked from 30 to 730), `updated_at` and `updated_by_id` (a foreign key to `users`, RESTRICT). Not seeded: the defaults apply until it is saved.
- `social_accounts`: `platform` (`facebook` or `instagram`) and `status` (`ok`, `needs_attention`, `disconnected`), both checked, `external_id` (the platform's own id, unique per platform), `name`, `username`, `status_note`, `last_checked_at` and `created_at`.
- `Down` drops both tables, deletes people's grants and revokes of the three permissions, then the permissions and the domain (which fails on purpose while someone still belongs to it). The model now has 116 tables.

The `SocialLibrary` migration (3 Dec 2026) creates two tables for the social media library ([social-media.md](social-media.md#the-library)); no existing table or row changes.
- `social_uploads`, shaped like `portal_uploads`: `client_token` (unique per person), `storage_key` (unique), `store_upload_id`, `file_name`, `size_bytes` (above zero), `status` (the same five as a portal upload), `asset_id` (the library item it became; a foreign key to `social_assets`, RESTRICT), `created_by_id` (a foreign key to `users`, RESTRICT), `created_at` and `last_activity_at`.
- `social_assets`: `kind` (`photo`, `video`), `status` (`processing`, `ready`, `failed`) and `source` (`upload`, `website`, `project`, `generated`), all checked; `source_ref` (a website picture's file id, a project file's id, or the `social_generations` row that made it), `name`, `content_type`, `original_bytes` (above zero), `stored_bytes`, `width`, `height`, the keys `original_key`, `working_key` and `thumb_key` with `working_content_type`, `failure_note`, `note`, `credit`, `uploaded_by_id` (a foreign key to `users`, RESTRICT), `created_at`, `files_deleted_at` and `deleted_at`.
- `Down` drops both. The model now has 118 tables.

The `SocialPosts` migration (3 Dec 2026) creates four tables for social media posts ([social-media.md](social-media.md#posts)); no existing table or row changes.
- `social_posts`: `status` (`draft`, `awaiting_approval`, `scheduled`, `publishing`, `published`, `partly_published`, `failed`; checked), `caption`, `pillar` (40), `scheduled_at` (checked to be set unless the post is a draft or awaiting approval), `published_at`, `by_proton`, `ai_label` (null leaves Instagram's AI label to Hourline; true or false is a person's choice, with `ai_label_set_by_id`, a foreign key to `users`, RESTRICT, and `ai_label_set_at`), `created_at` and `updated_at`, `submitted_at`, `approved_at`, `deleted_at`, and who created, last changed, submitted and approved it (foreign keys to `users`, RESTRICT). Indexed on `(status, scheduled_at)` and `(deleted_at, created_at)`.
- `social_post_media`: `post_id` (cascades), `asset_id` (a foreign key to `social_assets`, RESTRICT), `position` and `alt_text`. A picture is in a post once (unique on `(post_id, asset_id)`).
- `social_post_targets`: `post_id` (cascades), `account_id` (a foreign key to `social_accounts`, RESTRICT), `placement` (`feed`, `story`, `reel`) and `status` (`pending`, `publishing`, `published`, `failed`, `unknown`, `missed`), both checked, its own `caption`, `progress` (what the platform has answered so far, as JSON), `external_id`, `permalink`, `attempts` (checked not negative), `next_attempt_at`, `error_message`, `publishing_started_at` and `published_at`. A post goes to a place once (unique on `(post_id, account_id, placement)`); indexed on `status`.
- `social_renders`: `post_media_id` (cascades), `shape` (`feed`, `vertical`; checked), `storage_key` (unique), `width`, `height`, `size_bytes`, `design_state` (kept for the image editor) and `created_at`. One per picture and shape (unique).
- `Down` drops all four. The model now has 122 tables.

The `SocialNotifications` migration (3 Dec 2026) lets a person mute the new `social` group of pushes ([social-media.md](social-media.md#notifications)): the check `ck_user_notification_mutes_category` takes `social`. No table or row changes. `Down` deletes the `social` mutes, which the narrower check would refuse, then restores it.

The `SocialBranding` migration (3 Dec 2026) adds two nullable columns to `social_settings` ([social-media.md](social-media.md#the-image-editor)): `logo_asset_id` (a foreign key to `social_assets`, RESTRICT, indexed) and `caption_sign_off` (500). No existing row changes. `Down` drops both.

The `SocialCampaigns` migration (3 Dec 2026) is additive ([social-media.md](social-media.md#campaigns)): no existing row changes.
- `social_campaigns`: `name` (150), `brief` (4,000), `website_project_id` (a foreign key to `website_projects`, SET NULL: a website project can be deleted and its campaign stays), `project_id` (a foreign key to `projects`, RESTRICT), `by_proton`, `created_by_id` (a foreign key to `users`, RESTRICT), `created_at`, `updated_at` and `deleted_at`. Indexed on `(deleted_at, created_at)`.
- `social_posts.campaign_id` (nullable; a foreign key to `social_campaigns`, RESTRICT).
- `social_assets.project_id` (nullable; a foreign key to `projects`, RESTRICT), and `project` joins the sources its check takes.
- `Down` drops the table and both columns; library pictures brought in from a project stay, as uploaded ones. The model now has 123 tables.

The `SocialAnalytics` migration (3 Dec 2026) is additive ([social-media.md](social-media.md#analytics)): no existing row changes.
- `social_published_items`: `account_id` (a foreign key to `social_accounts`, RESTRICT), `external_id` (the platform's id; unique with the account), `target_id` (a foreign key to `social_post_targets`, RESTRICT, unique; null for something not made in Hourline), `format` (`picture`, `carousel`, `video`, `reel`, `story`, `text`, `link`), `published_at`, `permalink`, `caption`, `thumbnail_key`, `boosted` and `created_at`.
- `social_post_metrics`: `item_id` (a foreign key to `social_published_items`, RESTRICT), `day`, `age_days` (whole days out when read), `settled` (read at 28 days or later, or backfilled), `reach`, `views`, `likes`, `comments`, `shares`, `saves`, `reposts`, `profile_visits`, `follows`, `link_clicks`, `clicks`, `replies`, `nav_forward`, `nav_back`, `nav_exit`, `nav_next`, `watch_ms_avg`, `watch_ms_total`, `skip_rate`, `plays`, `paid_views`, `paid_likes`, `paid_comments`, `views_followers`, `views_non_followers` (all nullable: a figure the platform didn't give) and `fetched_at`. One row per item and day (unique).
- `social_account_metrics`: `account_id` (a foreign key to `social_accounts`, RESTRICT), `day`, `followers`, `reach`, `views`, `interactions`, `accounts_engaged`, `follows_gained`, `unfollows`, `profile_link_taps`, `page_views`, `video_views`, `reach_7d`, `reach_28d`, `paid_views` and `fetched_at`. One row per account and day (unique).
- `social_account_breakdowns`: `account_id`, `day`, `metric` (`reach`, `views`, `interactions`), `dimension` (`content_type`, `follow_type`, `contact_button`), `key` (the platform's own) and `value`. Unique together.
- `social_audience_snapshots`: `account_id`, `day`, `audience` (`followers`, `engaged`, `reached`), `dimension` (`country`, `city`, `age`, `gender`, `age_gender`), `key` and `value`. Unique together. Kept for ever: the platforms keep no history of it.
- `social_follower_hours`: `account_id`, `day`, `hour` (0 to 23, company time; checked) and `online`. Unique together.
- `social_ad_breakdowns`: `campaign_id` (a foreign key to `social_ad_campaigns`, RESTRICT), `day`, `dimension` (`platform`, `position`, `age_gender`, `country`), `key`, `spend`, `reach`, `impressions`, `clicks` and `results`. Unique together.
- `social_link_visits` (the `SocialLinkVisits` migration, 11 Dec 2026): `day`, `source` (`instagram`, `facebook`), `medium` (`social`, `paid_social`), `campaign` (the tag: `hl-bio` or `hl-c{id}`), `sessions`, `visitors`, `contact_sends`, `read_at`. Unique on (`day`, `source`, `medium`, `campaign`). Totals from Google Analytics for Hourline's tagged links, nothing about one visitor; the last 7 days are read again each day ([social-media.md](social-media.md), "Business outcomes"). The tag is text, not a foreign key: a removed campaign keeps its visits.
- `website_enquiries` (the `WebsiteEnquiries` migration, 11 Dec 2026): `name`, `email`, `phone`, `message` (what the contact form sent), `source`, `medium`, `campaign` (the tags its visitor arrived by, when plain), `received_at`, `status` (`new`, `contacted`, `became_client`, `not_interested`), `note`, `handled_by_id` (users, RESTRICT), `handled_at`, `client_id` (clients, SET NULL). Indexed on (`status`, `received_at`) and (`campaign`, `received_at`). **Personal data:** rows with no client are deleted 12 months after `received_at`. The same migration seeds `social_enquiries:view` for `admin` and `super_admin`.
- The `SocialAnalyticsData` migration (10 Dec 2026) adds the five tables above that are new, the new columns of `social_post_metrics`, `social_account_metrics` and `social_ad_metrics` (`link_clicks`, `post_engagements`, `video_plays`, `watch_ms_avg`, `frequency`), and `social_ad_campaigns.item_id`. It renames `social_post_metrics.target_id` to `item_id` and makes an item, **with the place's own id**, for every place that is out or already has readings, so no reading is rewritten; each reading gets its `age_days` and `settled` (by the UTC calendar). `Down` deletes the readings of items not made in Hourline, which have no place to return to, and points the rest back at their places. The model now has 151 tables.
- `social_metric_checks` (the `SocialMetricChecks` migration, 10 Dec 2026): `level` (`instagram_account`, `instagram_post`, `instagram_reel`, `instagram_story`, `facebook_page`, `facebook_post`, `facebook_reel`, `facebook_story`), `metric` (the platform's own name), `status` (`answers`, `empty`, `refused`, `not_asked`), `note` and `checked_at`. One row per level and metric (unique), replaced by each check. No data changes; `Down` drops the table.
- The permission `social_analytics:view`, limited to `social`, for super admins and admins (so, by default, social media's own admins).
- `Down` drops both tables and deletes the permission, with its role rows and any personal grants. The model now has 125 tables.

The `SocialVideo` migration (3 Dec 2026) adds one nullable column ([social-media.md](social-media.md#video)): `social_assets.duration_ms`, a video's length. No existing row changes, and no table is added. `Down` drops it.
- Nothing else was added for video: a video's ready file is a `social_renders` row like a picture's (shape `vertical`), with its cut in `design_state`, the key its file will have in `storage_key`, and a `size_bytes` of 0 while the file is being made and -1 when it couldn't be made.

The `LeadSearch` migration (8 Dec 2026) is additive ([lead-search.md](lead-search.md#data), [research.md](research.md)): no existing table or row changes.
- The `leads` row in `domains` ("Lead Search"), a service, and the permissions `lead_search:view` and `lead_search:run`, limited to `leads`, held by super admins only.
- `research_costs`: `service` (`lead_search`) and `provider` (`anthropic`, `exa`), both checked, `purpose` (40), `model`, the token counts, `web_searches`, `web_fetches`, `units`, `cost_usd` (12,6; checked not negative), `estimated`, `search_id` (no foreign key: each service has its own searches) and `occurred_at`. Indexed on `(service, occurred_at)` and `(service, search_id)`.
- `research_sources`: `domain` (unique), `may_read`, `may_quote` (checked: only a site that may be read may be quoted), `reason` (300), `created_at` and `updated_at`. Seeded with Facebook, Instagram, LinkedIn, Reddit, TikTok, Twitter and X, none of which may be read.
- `lead_search_settings`: `id` (checked to be 1), the profile (`description` and the JSON lists `services`, `project_types`, `markets`, `ideal_clients`, `exclusions`, `signals`), `pages_to_check` (checked from 1 to 100), `updated_at` and `updated_by_id` (a foreign key to `users`, RESTRICT). Seeded from the Stage 0 pilot's profile.
- `lead_objectives`: `code` (unique), `market` (`CHAR(2)`), `language`, `dialect`, `city`, `category`, `window` (`signal`, `tender`) and `intent`, both checked, `brief`, `queries` (JSON), `active`, `high_value`, `needs_review`, `created_at` and `updated_at`. Seeded with the pilot's 72 objectives (the twelve `SP-*` off; `EN-02`, `EN-19` and `FR-03` high value; the Arabic ones needing review). `window` is a reserved word in MySQL, so raw SQL quotes it.
- `lead_search_runs`: `kind` (`search`, `deeper_look`), `status` and `stop_reason`, all checked, `lead_id` (checked: set exactly for a deeper look; a foreign key to `leads`, RESTRICT), `started_by_id` (a foreign key to `users`, RESTRICT), `estimate_usd`, `cap_usd` and `spent_usd` (checked not negative), the counts, `cancel_requested`, `queued_at`, `started_at` and `finished_at`. Indexed on `status` and `queued_at`.
- `leads`: `url` and `url_key` (2,048), `url_hash` (`CHAR(64)`, unique), `organisation`, `private_person` (checked: a private person has no organisation stored), `description`, `service`, `market`, `city`, `language`, `stage`, `intent`, `label`, `date_source` and `status` (each checked), `label_reason`, `published_on`, `deadline` (indexed), `score` (checked from 0 to 100), `client_id` (a foreign key to `clients`, SET NULL) with `client_match` (`existing`, `possible`; checked). The API sets both together; MySQL allows no check tying them, since the key sets null, so a deleted client leaves a match that reads as none, `note`, `decided_by_id` (a foreign key to `users`, RESTRICT), `decided_at`, `looked_into_at`, `deeper_look_note`, `checked_at`, `created_at` and `updated_at`. Indexed on `(status, label)`.
- `lead_evidence`: `lead_id` (cascades), `field`, `quote` (500), `page_url`, `confirmed`, `source` (`check`, `deeper_look`; checked), `run_id` (a foreign key to `lead_search_runs`, RESTRICT) and `created_at`.
- `lead_hits`: `lead_id` (cascades), `run_id` and `objective_id` (foreign keys, RESTRICT) and `approach` (`exa_search`, `claude_search`; checked). Unique on `(lead_id, run_id, objective_id, approach)`; indexed on `(objective_id, run_id)`.
- `Down` deletes people's grants and revokes of the two permissions first; someone still in the `leads` domain keeps its row, and `Down` fails, on purpose.

The `CompanyCashBook` migration (10 Dec 2026) adds the cash book's two tables ([company.md](company.md#cash-book)); no existing row changes.
- `company_cash_openings`: `year` (the key), `amount` (`decimal(18,2)`, below zero when owing), `reason` (300), `set_by_id` (a foreign key to `users`, RESTRICT) and `set_at`.
- `company_cash_adjustments`: `day` (indexed), `amount` (`decimal(18,2)`, never 0: `ck_company_cash_adjustments_amount_not_zero`), `reason` (300), `created_by_id` (a foreign key to `users`, RESTRICT) and `created_at`.
- `Down` drops both. The model now has 135 tables.

The `SupportStaff` migration (10 Dec 2026) adds the role `staff` ("Support staff", rank 0) for people paid with no account ([employees.md](employees.md#support-staff)). `ck_users_super_admin_has_no_domain` now lets support staff have no domain, `ck_users_active_has_credentials` lets them be active without a password, and the new `ck_users_staff_has_no_password` keeps them without one. No existing row changes and no table is added. `Down` restores the two checks, drops the new one and deletes the role.

The `SocialPlanRuns` migration (10 Dec 2026) adds the two tables of "Plan with Proton" runs ([social-media.md](social-media.md#planning-with-proton)); no existing row changes.
- `social_plan_runs`: `started_by_id` (a foreign key to `users`, RESTRICT), `date_from` and `date_to` (`ck_social_plan_runs_period`: the last day not before the first), `status` (`queued`, `running`, `done`, `failed`, `stopped`; checked), `cost_usd` (`decimal(12,6)`, the campaigns' estimated cost added up), `media_limit_usd` (`decimal(10,2)`, what Proton may spend on Higgsfield media for the run, 0 for none; `ck_social_plan_runs_media_limit_non_negative`), `created_at`, `started_at` and `finished_at`. Indexed on `(status, created_at)`.
- `social_plan_run_campaigns`: `run_id` (cascades), `campaign_id` (a foreign key to `social_campaigns`, RESTRICT; a campaign is only ever soft-deleted), `position` (unique with `run_id`), `status` (`queued`, `running`, `done`, `failed`, `skipped`; checked), `posts_scheduled` (checked not negative), `cost_usd` (`decimal(12,6)`), `error` (500), `summary` (2,000: Proton's own words on what it planned), `started_at` and `finished_at` (indexed: the estimate reads the latest finished campaigns).
- `social_generations`: `submit_key` (a unique GUID, sent as Higgsfield's `Idempotency-Key`), `kind` (`animate`, `transition`, `relight`, `stage`) and `status` (`queued`, `running`, `done`, `failed`, `refused`), both checked; `source_asset_id`, `second_asset_id` and `result_asset_id` (foreign keys to `social_assets`, RESTRICT: an item is only ever soft-deleted), `preset` (40; `own` for a person's own prompt), `duration_seconds` (checked above zero when set), `note` (300), `prompt` (1,000: the person's own prompt exactly as sent; migration `SocialPrompts`, 15 Dec 2026), `endpoint_id` and `external_request_id` (120), `estimate_usd` and `cost_usd` (`decimal(12,6)`, checked not negative), `error` (300), `requested_by_id` (a foreign key to `users`, RESTRICT), `by_proton`, `plan_run_id` (a foreign key to `social_plan_runs`, RESTRICT, indexed: the run it was made for, which counts it against its media limit; migration `SocialPlanRunMedia`, 15 Dec 2026, which also adds `media_limit_usd`), `created_at` (indexed: the month's spending), `submitted_at` and `finished_at`. Indexed on `(status, id)`, the worker's queue. Migration `SocialGenerations` (15 Dec 2026), which also widens `ck_social_assets_source` and adds the posts' AI label; going back turns `generated` items into `upload` ones first.
- `social_prompts`: `kind` (the recipe: `animate`, `transition`, `relight`, `stage`, checked), `name` (80, unique with `kind`), `text` (1,000), `created_by_id` (a foreign key to `users`, RESTRICT), `created_at` and `updated_at`. Saved only when a person chooses to; a job keeps its own copy of the text, so a row is changed or deleted freely. Migration `SocialPrompts` (15 Dec 2026), which also adds `social_generations.prompt`.
- `social_generation_caps`: `month` (a date, the first of the month the cap applies from), `amount_usd` (`decimal(12,2)`, checked not negative by `ck_social_generation_caps_amount`), `note` (200), `set_by_id` (a foreign key to `users`, RESTRICT) and `set_at`. Rows are never edited: a month's cap is the newest row from it or before, else `Social:Higgsfield:MonthlyCapUsd`. Indexed on `(month, id)`. Migration `HiggsfieldSpending` (15 Dec 2026), which also seeds the `higgsfield_budget:manage` permission for super admins; `Down` removes grants of it made to people, the permission and the table. The model now has 155 tables ([social-media.md](social-media.md#spending-and-the-cap)).
- `Down` drops both. The model now has 133 tables.

The `HolidayStartTimes` migration (10 Dec 2026) adds `company_holiday_days.start_minute` (nullable `smallint`, minutes after midnight on the quarter hour, checked by `ck_company_holiday_days_start_minute`): a holiday day that starts at an hour ([company.md](company.md#company-holidays)). Existing days stay whole days; no row changes. `Down` drops the check and the column.

The `CompanyBranding` migration (11 Dec 2026) adds the company's look to `company_settings` ([company.md](company.md#branding)): `brand_theme` (`varchar(20)`, `default` or `monochrome`, checked by `ck_company_settings_brand_theme`), `orb_style` (`varchar(20)`, `colour` or `greyscale`, checked by `ck_company_settings_orb_style`), and two nullable foreign keys to `files` (RESTRICT, indexed): `sign_in_picture_file_id` and `background_mark_file_id`. The existing row takes `default`, `colour` and no pictures, which is today's look. `Down` drops the keys, indexes, checks and columns.

The `ProtonMemoryFile` migration (14 Dec 2026) seeds the permission `proton_memory:use` for super admins and adds `proton_conversation_messages.memory` (nullable `json`): what Proton saved to or removed from the person's memory file with an answer, as it was shown ([proton.md](proton.md#the-memory-file-14-december-2026)). The memory files themselves are on the server's disk, not in the database. No existing row changes; `Down` removes grants of the permission made to people, the permission and the column.

The `ProtonOffers` migration (15 Dec 2026) adds `proton_offers` and `users.proton_speaks_first` (`tinyint(1)`, default `true`, so everyone already here has it on) ([proton.md](proton.md#asking-before-it-speaks-15-december-2026)). `proton_offers` is one row each time Proton asked a person whether it may tell them something: `user_id` (RESTRICT), `moment` (`day_start`, `page`, `news`; checked), `project_id` (nullable, SET NULL), `items` (`text`: which rule fired on which record, comma-separated, no figures), `text` and `ask` (300), `created_at`, `answered_at` and `answer` (nullable; `accepted`, `declined`, `ignored`, `aloud`; checked), indexed on (`user_id`, `created_at`). No existing row changes beyond the new column's default.

The `ProtonFollowUps` migration (15 Dec 2026) adds `proton_commitments` and `proton_actions.run_at` (nullable `datetime(3)`), and `scheduled` to the statuses `ck_proton_actions_status` allows ([proton.md](proton.md#following-up-15-december-2026)). `proton_commitments` is what a person asked Proton to keep track of: `user_id` (RESTRICT), `kind` (`promise`, `waiting_on`, `reminder`; checked), `text` (`varchar(300)`), `due_at`, and optional links `project_id` and `client_id` (SET NULL: a deleted record leaves the note) and `person_id` (RESTRICT), `status` (`open`, `done`, `dropped`; checked), `created_at`, `closed_at` and `last_raised_at` (when its owner was last told). Indexed on (`user_id`, `status`, `due_at`) for a person's list and (`status`, `due_at`) for the minute's check. Its Down turns any change still `scheduled` into `cancelled` before restoring the old check.

The `MeetingNotesLogPhotosTranscripts` migration (15 Dec 2026) adds what Proton needs to know the work ([proton.md](proton.md#knowing-the-work-15-december-2026)): `project_meetings.notes` (nullable `longtext`), `notes_updated_at` (nullable `datetime(3)`) and `notes_updated_by_id` (a foreign key to `users`, RESTRICT, indexed); `site_logs.voice_transcript` (nullable `longtext`) and `voice_transcribed_at` (nullable `datetime(3)`); `company_settings.voice_transcripts` (`tinyint(1)`, default `false`); and the table `site_log_photos` (`site_log_id`, `file_id`, `position`), keyed by the log and the file, which goes with its log (CASCADE) and keeps its file (RESTRICT), indexed on `file_id` for the file cleanup. No existing row changes. The model now has 159 tables.

The `ProtonUsageDiagnostics` migration (24 Dec 2026) adds `proton_usage.diagnostics` (nullable `json`): how a question ran, for finding out why one ended as it did ([proton.md](proton.md#how-far-a-question-goes)). Tool names, counts, times and limits, never words or data. Rows from before it, voice sessions and suggestions have none, no existing row changes, and `Down` drops the column. MySQL 8.4 adds it without rebuilding the table, and an API from before it runs on either side of it.

The `Opportunities` migration (28 Dec 2026) is additive ([lead-search.md](lead-search.md#opportunities)): no existing table or row changes. It adds two tables and seeds two permissions, `opportunity:view` and `opportunity:manage`, for super admins.
- `opportunities`: the work the company is trying to win. `name` (`varchar(160)`), `organisation`, `service`, `market`, `city`, `source` and `introduced_by`; `stage` with `stage_since`, `next_step` with `next_step_on`, `lost_reason` and `closed_at`; the contact's `contact_name`, `contact_role`, `contact_email` and `contact_phone`. `lead_id`, `website_enquiry_id` and `social_lead_id` name the record it was made from (SET NULL, each unique, so a record makes one opportunity), `client_id` the client it became (SET NULL), and `owner_id` and `created_by_id` are people (RESTRICT). Checks hold the enums, a reason exactly while it is lost, a closing time exactly while it is won or lost, and no date without a next step. That a won one has a client, and that one names a single record, are the API's to hold: MySQL allows no check on a column whose foreign key sets it to null. Indexed on (`stage`, `next_step_on`) and (`owner_id`, `stage`).
- `opportunity_events`: its history, only added to: `kind`, `from_stage`, `to_stage`, `text` (`varchar(1000)`), `by_id` (RESTRICT) and `created_at`. It goes with its opportunity (CASCADE). Indexed on (`opportunity_id`, `created_at`) and (`to_stage`, `created_at`), the second for what reached each stage in a month.

`Down` removes grants of the two permissions made to people, the permissions and both tables. An API from before it runs on either side of it. The model now has 161 tables.

`company_settings`, `domain_settings` and `billing_settings` are not seeded. They need the real company name, invoice prefixes and bank details.

## Who connects

The running API connects as its own user (`MYSQL_API_USER`), granted `SELECT, INSERT, UPDATE, DELETE` on the
schema and nothing else: it can't create, alter or drop tables. Only the migrations connect as the schema owner
(`MYSQL_USER`). Each deployment creates the API user, or updates its password, with `deploy/api-db-user.sh`.

## Migrations

In **cmd**, set the environment once per window (see [local-development.md](local-development.md)):

```bat
set ASPNETCORE_ENVIRONMENT=Development

rem Create a migration (after approval)
dotnet ef migrations add <Name> --project ID-Indetails.api --output-dir Data/Migrations

rem Review the SQL it will run
dotnet ef migrations script --project ID-Indetails.api

rem Apply it - only with explicit approval
dotnet ef database update --project ID-Indetails.api
```

In bash (Git Bash, WSL, macOS or Linux):

```bash
# Create a migration (after approval)
ASPNETCORE_ENVIRONMENT=Development dotnet ef migrations add <Name> --project ID-Indetails.api --output-dir Data/Migrations

# Review the SQL it will run
ASPNETCORE_ENVIRONMENT=Development dotnet ef migrations script --project ID-Indetails.api

# Apply it — only with explicit approval
ASPNETCORE_ENVIRONMENT=Development dotnet ef database update --project ID-Indetails.api
```
