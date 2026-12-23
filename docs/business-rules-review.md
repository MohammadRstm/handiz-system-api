# Business rules from the prototype update (28 Sep 2026)

The Hourline prototype changed around 27 September: the Execution pricing model was replaced, and working schedules, an hours ledger and pay views were added. The schema was updated for it in the `ExecutionPricingAndWorkingTime` migration (see [database.md](database.md)).

This file records the business decisions taken at the same time, so they're applied when the API features are built. It also lists what is still open.

## Decided

| # | Rule | Where it is enforced |
|---|---|---|
| 1 | **Working time is dated.** The company working week, the break, the overtime multiplier and personal schedules only apply from their effective date. A change never rewrites past months' overtime, hours or pay. | Schema (dated tables) |
| 2 | **Excused time is paid** by default. Each excuse has an `is_paid` flag for unpaid leave. Leave types are deferred; company holidays came on 2 Dec 2026 (decision 30). | Schema; API / payroll calculation |
| 3 | **A finalised Execution project is locked.** Nobody, admins included, can add, edit or delete its site expenses or labour until it is reopened. *(The prototype still lets admins edit after finalise; the backend won't.)* | API |
| 4 | ~~**A stated material's price is frozen.**~~ *Superseded (Oct 2026): client statements were removed and a site's price comes from BOQs ([execution.md](execution.md#boqs-and-variation-orders)). A site expense is a plain cost.* | gone |
| 5 | **Execution has no internal projects.** Every site is for a client. | Schema (CHECK) |
| 6 | **The initial payment is flagged** with `payments.is_initial`, not recognised from its note text. At most one live initial payment per project. | Schema (generated column + unique index) |
| 7 | **Labour defaults are admin-only** (`labour_report:manage`), per the permission catalogue. *(The prototype lets employees change them; the backend won't.)* | API / permissions |
| 8 | **One company-wide working week**, editable by super admins only (`working_time:manage`). People with different hours get a personal schedule (`schedule:manage`, super admins). Excusing hours is also super-admin only (`hours:excuse`). | Permissions |
| 9 | **Working-time and schedule changes start today or later**, never in the past, so closed months never change. A change dated in the future may be replaced before it starts. | API |
| 10 | **A missed working day deducts the full paid day.** In a closed month, each whole working day with no in-hours work and no excuse deducts required hours plus the break (8h on a 9–5 day) from salaried pay. Any other shortfall deducts the missing hours. | Payroll calculation |
| 11 | **Made-up overtime** comes from all of the month's overtime, in date order (as in the prototype). | Payroll calculation |
| 12 | **Salaries are always calculated.** No month-close snapshot for now. | Payroll calculation |
| 13 | **Mid-month joiners are pro-rated on their own working days** (personal schedule, otherwise the company week), not a fixed Monday–Friday, by the paid hours of those days. A salary's hourly rate is worked out each month: the salary ÷ that month's paid hours, so the salary stays fixed (6 Oct 2026: no special rule for the 31st). Overtime is paid at the pay's overtime rate × the multiplier, whatever the month: the salary ÷ 184 unless an admin typed another, stored with each pay change (28 Oct 2026, the client; it was the salary ÷ 173.33). Project labour cost prices overtime the same way. | Payroll calculation |
| 14 | **The hours ledger** applies to Design employees only, from the month they joined. Admins and Execution staff have none. | Payroll calculation |
| 15 | **The Salaries page lists everyone with a pay record**, admins included. Super admins appear only if they have pay. | API |
| 16 | **Company overhead:** amount changes are dated (past months keep their cost), totals are kept per currency, and "cancel" ends a line at the end of the current month. It can be resumed only before that date passes; after that, a new line is added. | API |
| 17 | ~~**A manual price equal to the automatic one is stored as automatic** (`client_price` NULL), so it keeps following the markup.~~ *Superseded (Oct 2026): materials became cost-only site expenses; client prices and markups were removed ([execution.md](execution.md#site-expenses)).* | gone |
| 18 | **No separate delivery date** for now: a site expense is dated by the day it was spent (`spent_on`, which defaults to the day it is recorded), labour by its day. *(Was open question 6.)* | Schema |
| 19 | **Unpaid excuses** are deducted from salaried pay: unpaid minutes at the hourly rate, an unpaid day off as the full paid day, an unpaid whole month as the whole salary. | Payroll calculation |
| 20 | ~~**Hourly staff** are paid for what they log~~. *(Gone on 15 Nov 2026, decision 27: there is no hourly pay.)* | Payroll calculation |
| 21 | **Admins and super admins are paid a fixed monthly salary** and log no hours (6 Oct 2026): no overtime, no hours ledger; a salary is required when inviting them. Both come off the company's net profit (7 Oct 2026; until then only super admins' did), and any hours they logged cost their projects nothing. Both go by month (23 Oct 2026): a month with any day as an admin or super admin is a fixed salary, and earlier months keep their own role. Until then everything went by the role today, so a promotion wiped the past labour cost of someone's projects and changed their past pay. | Payroll calculation |
| 22 | **Project pay leaves paid breaks out.** A break isn't worked on any project, so project pay covers logged hours and overtime only. It needs `salary:view`. | Project pay report |
| 23 | **Leavers stay in past months** (29 Sep 2026). `users.deactivated_at` records when an account was deactivated (cleared on reactivation; backfilled from the latest `employee_deactivated` event). Salaries (list, detail, CSV, totals), the month-end alert and project pay include everyone active at any point in the month, with the final month pro-rated to the leaving day like a joining month, and the hours ledger ending there. | Schema (`UserDeactivatedAt` migration); payroll calculation |
| 24 | **Employment is dated periods** (30 Sep 2026, open questions 4 and 5). Leaving ends a period on the last working day the admin gives (today by default, never reaching back into a closed month), which is paid. Being taken back starts a new period, and the days away between two periods are neither paid nor expected. When the time away began earlier in the same month, the admin says whether it is paid: if so, the period simply continues and the days away are excused as paid. | Schema (`EmploymentPeriods` migration); API; payroll calculation |
| 25 | **The break is logged from 1 December 2026** (28 Oct 2026). The company week's break is 0 from that day, so the whole 8-hour day is required and logged: logging all of 9–5 is no longer an hour of overtime, and no paid break is added to hourly pay, missed-day deductions or project cost (M1). The rules are unchanged, since a day with no break already works this way, and November 2026 and earlier keep their paid 60-minute break (decision 1). | Company working-time setting |
| 26 | **A salary's overtime is paid only past 184 hours a month** (1 Nov 2026). From 1 November 2026, a salaried employee is paid overtime only for the hours counted (everything logged plus paid excuses) past the month's threshold: the working time's 184 hours, or the month's expected hours if more. It is fixed, so a mid-month joiner rarely reaches it. Overtime still makes up a short month first. Hourly pay and fixed salaries are unchanged. Projects carry no overtime premium for those salaries (a company cost). Employees see their overtime as before; Salaries shows both what was logged and what was paid. The threshold is a dated working-time setting (0 turns it off), and the suggested overtime rate is the salary ÷ the same hours. | Schema (`OvertimeThreshold` migration, which also adds the 1 December 2026 working time with no break, decision 25); API; Salaries and settings |
| 27 | **Everyone is paid a monthly salary** (15 Nov 2026, the owner). Hourly pay is gone, with the `basis` column: the migration turned each hourly row into a monthly one with its amount unchanged and the overtime rate a salary gets (amount ÷ 184), and left every monthly row exactly as it was. The only hourly row in production was a test account's. Decisions 20 and T5's hourly part no longer apply. | Pay history; payroll calculation |
| 28 | **Pay changes are dated and correct what follows; pay is per day** (15 Nov 2026, the owner). A change asks from when: today by default, any earlier day, closed months included, never a future one. A change dated D replaces every active entry from D on (kept, superseded), so a mistake is fixed by a change on its day. A currency change starts on the 1st. Each working day earns the salary in force that day × its paid minutes ÷ the month's, so Salaries and project labour follow the same date; the shortfall and excused minutes use the month's blended rate. The form previews every month's salary, advance repayments and the projects' labour and profit before saving. This replaces the append-only rule and the whole month on its last day's pay. | Pay history; payroll calculation; preview |
| 29 | **A pay change past the profit floor is held for the super admins** (15 Nov 2026, the owner). When re-pricing from its day would take a running client project's profit to zero or below, the change is held (blocked change `pay_change`). Only super admins are told, with no amounts, and only they force or dismiss it; nobody decides their own. A forced change stays the requester's, and the employee hears of it only when it lands. A hold made before the person's pay changed again can only be dismissed. | Pay change; blocked changes |
| 30 | **Company holidays** (2 Dec 2026, the owner; open question 1). Super admins add holidays on the company overview: a name and its days, from 1 November 2026, any day after that, closed months included (pay follows). Each day is a paid day off for Design employees who work it, a company cost (paid leave): the hourly rate doesn't change, and it counts toward the overtime threshold. It wins over time off and hand excuses. Hours logged on it wait for a super admin's approval, as on a day of time off, and hours already there when it is added become overtime. All staff see holidays; clients don't. See [company.md](company.md#company-holidays). | Holidays; payroll calculation; work entries |

## Decided for Design work (28 Sep 2026)

Taken when the Design work API was built (see [design.md](design.md)).

| # | Rule |
|---|---|
| D1 | **The timer runs in the client.** Stopping it logs an ordinary entry; nothing is stored while it runs. |
| D2 | **Nobody edits someone else's entries**, admins included. Whoever holds `work_entry:create` logs their own work: Design employees only (admins and super admins log no hours since 6 Oct 2026). |
| D3 | **Entry rules are enforced on the server.** An entry is locked once past the edit window (counted from when it was logged) or while its project no longer accepts work. 5 minutes to 16 hours, in whole minutes. With future entries allowed, any end time is accepted. |
| D4 | **A work entry can carry one photo, video or document** (PDF, Word, Excel, PowerPoint, CSV since 24 Nov 2026; `attachmentFileId`), an upload of its author's, readable by whoever may read the entry (30 Sep 2026, with file uploads; see [files.md](files.md)). |
| D5 | **Comments can't be edited or deleted.** Posting a comment to the team group chat is refused until messaging exists. |
| D6 | **Logged-work notifications** go to active people holding `work_entry:view_all` in Design, never the author. |
| D7 | **Domain settings aren't seeded.** A domain uses the defaults until its admins save. Each domain's admins (`domain_settings:manage`) edit their own row. Of the notification settings, `notifyEntry`, `notifyProject` (N4), `notifyIdle` and `weeklySummary` (N7) are used; `autoArchive` is used by the auto-archive job (A4). |
| D8 | **Money in the activity feed** shows without its amount to people without `financial:view`. Company-level events need `company:view`. |
| D9 | **Logging doesn't add project members.** |
| D10 | **Employees set meetings.** `meeting:create` (every role, `MeetingCreatePermission` migration) sets meetings and moves or removes your own; `meeting:manage` covers anyone's. Nobody moves someone else's meeting without `meeting:manage` (the prototype let anyone drag any meeting). Meetings were Design-only at first; since 29 Sep 2026 Execution sites have them too, as in the prototype, and both permissions apply in both domains (`MeetingsInBothDomains` migration). Since 28 Oct 2026 (the client): new meetings are set on active projects only, and `meeting:manage` also sets general meetings about no project, for chosen attendees (`GeneralMeetings` migration). |
| D11 | **Past months never change** (29 Sep 2026). Work entries that start before the current company month can no longer be logged, edited, moved (the day timeline's swaps and moves included), deleted or restored, by anyone (`422 month_closed`). Excusing hours stays the way to correct a closed month. Since 23 Nov 2026 a super admin may reopen any closed month for logging until a day (see design.md, Reopened months). Known exception: a backdated pay change still changes a closed month's salary; it is out of scope for now. The month just ended stays open through the 1st, so an evening's work can still be logged after midnight (30 Sep 2026). |
| D12 | **Overtime on someone's profile** (29 Sep 2026). `GET /api/employees/{id}/overtime` (`work_entry:view_all`) shows their overtime like their own page does, but which of it made up missing hours is pay information: only callers with `salary:view` get it, as in the prototype where only super admins see it. Their hours ledger (`GET /api/employees/{id}/hours`) needs `salary:view` altogether. |
| D13 | **Announcements** (28 Oct 2026, the client). One chat every active member of staff reads, the website's staff included; only `message:announce` writes in it, the super admins by default (`Announcements` migration). Members are told by push and the messages badge, with no bell notification. What was announced before someone joined doesn't count as unread for them (our call, so a new hire doesn't start with the whole history unread); they can still read it. |
| D14 | **Made-up hours** (23 Dec 2026). A short day whose hours were made up by overtime shows as made up, not short. The overtime that makes up a month's missing hours fills its oldest short day first, however little it is short, whether worked before or after it, and never another month's. The employee sees overtime, made up and real overtime; on someone else's profile the last two stay pay information, as in D12. Pay doesn't change: it already took made-up hours off the month's earliest overtime. |

## Decided for the money summaries (29 Sep 2026)

See [finance.md](finance.md).

| # | Rule |
|---|---|
| M1 | **Everyone's paid break is labour cost** (7 required hours are 8 paid hours), on the days Salaries pays it, shared across the day's projects by in-hours minutes. Project pay (decision 22) still leaves breaks out. *(Changed on 29 Sep 2026: it was hourly staff only.)* There is no break to share from 1 December 2026, when the break is 0 (decision 25). |
| M2 | **A client's margin follows the project rule** as a whole: shown once all their projects are done, at least 5% of their revenue is recognised, or 10 hours are logged. *(The prototype showed it whenever there was revenue.)* |
| M3 | ~~Revenue in a period follows `Recognition`~~. **Replaced:** revenue in a period is the money received in it, counted on the day it arrived (the summaries, the Financials page, the company overview and its monthly chart). Overhead and admins' and super admins' salaries still count by the share of each month's calendar days the period covers. |
| M4 | **Every cost source is returned** on the dashboards and Financials, so the parts add up to the total. *(The prototype's Execution breakdowns left out materials and ground labour.)* |
| M5 | **The Execution dashboard has no hours cards**: key figures, money cards and projects by status only, as in the prototype. |
| M6 | **Without `financial:view`, invoice write responses hide what was paid**: no paid, balance or overdue figures, and paid or partly paid reads as sent. |
| M7 | **Money on the project list isn't sortable or filterable** on the server (the list is paged in the database); the Financials projects table has every project. |
| M8 | **One billing rule** (`Business/Billing/ProjectBilling`) for the project page, the project and client lists, the client pages and Financials. Invoices are converted at the rate of their issue day everywhere, so the project page and the lists always agree. |
| M9 | **Unconverted money is never dropped.** Costs with no rate are listed for the period they fall in (summary, each month, costs tab); list rows flag them (`hasUnconverted`); the company overview lists invoices and costs with no rate instead of counting them as 0. |
| M10 | ~~**Statement readers see the statement's money.**~~ *Superseded (Oct 2026) with the statements: client BOQs and VOs are read with `financial:view` or `project:pricing_manage`; holders of `boq:create` alone see only their own internal drafts.* |
| M11 | **The markup event keeps the exact markup** in its payload (`markup`, `prevMarkup`, as in the prototype), with no amount: the amount columns keep 2 decimals, so 12.5% was saved as 0.13. The feed shows that payload only with `financial:view`. Existing events were moved by the `MaterialMarkupEventPayload` migration: each project's latest one is exact, older ones keep their rounded value. *Since Oct 2026 markups are gone and nothing writes this event; the supervision rate event (`supervision_rate_set`) keeps its rates in its payload the same way.* |

## Decided for the admin views (29 Sep 2026)

| # | Rule |
|---|---|
| A1 | **Deadlines and money follow-ups cover both domains.** The prototype only shows the follow-ups and deadlines card on the Design dashboard, but its rules don't depend on the domain; the endpoints serve Design and Execution alike, and the client decides what to show. The cost warning (follow-up and notification) is Design only (30 Sep 2026): an Execution site's payment includes its materials at client price and its cost at what was paid, so its cost is past 85% from the first material. |
| A2 | **The project list keeps its newest-start default.** The prototype's default "recent activity" order is `sort=activity`; a project without work counts from when it was added (the prototype used its start date). A `year` alone filters projects open during that year (the prototype only filtered by quarter). |
| A3 | **The client list keeps its A-to-Z default** and sorts each column one way (numbers highest first, activity newest first); the prototype also let a second click reverse it. "Last activity" is the latest work on the client's projects, or when the client was added (the prototype's column sorted by the date added). |
| A4 | **Auto-archive needs 90 quiet days**: a completed project is archived only when its completion and its latest activity event are both 90 days old, so one still being billed stays out. *(The prototype only checked the completion date, and only when the setting was switched on.)* It runs hourly for each domain whose setting is on. |
| A5 | **Money insights are notifications to `financial:view` holders only**, with percentages and never amounts: the profit warnings (profit down to 10% of the agreed amount, and at zero or below, once per project ever; they replaced the 85% cost warning on 29 Oct 2026, see [projects.md](projects.md), "Profit floor"), the closing margin (when a client project is finalised) and the draft reminder (a draft still unissued 3 days after it was created; the prototype had no threshold). The prototype's monthly company-expenses notification is left out. |

## Decided for notifications (29 Sep 2026)

| # | Decision |
|---|---|
| N1 | **Assignees tick their own requirements.** `requirement:complete_own` (every role by default, `RequirementCompleteOwnPermission` migration) ticks a requirement assigned to you and unticks one you ticked yourself. The managers (`requirement:manage`) and the assignees hear about every tick. |
| N2 | **"The team's admin" is the domain's admins** for now: teams have no lead. |
| N3 | **Super admins get admin-level notifications** (work logged, materials, labour, clients, billing, ticked requirements) but not the broadcasts to a domain's people (new projects, status changes, added requirements). |
| N4 | **Added requirements roll into one notification** per person per project per day, and follow `notifyProject` like the other project news. |
| N5 | **No money in notifications.** Billing notifications name the invoice or project, never the amount. |
| N6 | **Live push** came with messaging: a `notifications` signal over the live connection tells the client to reload the bell (see C5). |
| N7 | **Scheduled notifications** run on an hourly timer and are keyed so each goes once: last week's summary, idle Design projects, requirements due tomorrow or overdue (deadlines up to a week old), overdue invoices, and the month-end short-hours alert. `notifyIdle` now also sends `project_idle`, and `weeklySummary` sends the summary. |
| N8 | **The month-end short-hours alert** goes to whoever holds `salary:view` (super admins by default), from the first of the month, naming the five people most short. This settles the old open question. |

## Decided for messaging (29 Sep 2026)

See [messaging.md](messaging.md).

| # | Decision |
|---|---|
| C1 | **Chats follow the organisation, not permissions.** A team chat is the team, its domain's admins and the super admins, worked out live; direct messages reach your own domain and the super admins. Someone granted a permission from the other domain doesn't join its chats. |
| C2 | **Moving someone moves their chats.** They lose the old team's chat, history included, and see the new team's whole history. |
| C3 | **No bell notifications for messages.** The messages badge (unread count and the "@" flag) covers them, as in the prototype. |
| C4 | **A team with chat history can't be deleted**, so history is never lost. |
| C5 | **Live updates** push small "something changed" signals over SignalR for messages and the bell, only once a request has succeeded; the client reloads what changed. One API instance for now: several would need a SignalR backplane. |
| C6 | **Whoever sent a message can delete it** (24 Nov 2026, first for voice messages, then for every message). It goes for everyone with its files, leaving nothing behind. A shared work-entry comment stays. |

## Carried over from the prototype as-is

- **Execution money:**
  - The agreed amount is the work price from the agreed BOQs plus supervision (material client prices are gone).
  - Ground labour is never billed.
  - Invoicing is open from project creation.
  - Payments on account are normal.
  - Cash profit = received − spent.
- **Client BOQs and variation orders** (they replaced the statements in Oct 2026): numbered `BQ-YYYY-NNN` and `VO-YYYY-NNN`, one sequence per prefix and year. They set the work price; they are not invoices and owe nothing by themselves.
- **Labour weeks** run Monday to Saturday.
- **Site expenses** are grouped by their item name (trimmed, lower-case), and also carry a category added with the cost-only rework in Oct 2026: since 23 Nov 2026 one of Execution's own expense categories (see finance.md).
- **The break** is paid, reduces only the required hours, and applies on days longer than 6 hours. The 6-hour threshold is a code constant, not a setting.
- **Overtime** is:
  - time outside the person's hours;
  - all time on a day off;
  - time within hours beyond the day's required hours.

  Overtime first makes up any shortfall in the month, and the remainder is paid at the multiplier.
- **Shortfall** (unexcused missing hours in a closed month) is deducted from the salary at the plain hourly rate. Nothing carries over between months.

## Decided on 30 Sep 2026

Answers to the questions raised after the helper sessions' work was merged.

| # | Rule |
|---|---|
| O3 | **PDFs are made on the server**, so invoices, quotes and BOQs can be emailed with them. The library is PDFsharp with MigraDoc (MIT licence, free for everyone). The layout starts plain and is refined later. The documents have no Arabic ([documents.md](documents.md)). |
| O4, O5 | **Employment is dated periods** (decision 24): leaving takes a last working day, and time away between two periods isn't paid unless it began that month and the admin says so. |
| O6 | **The month just ended stays open through the 1st** (D11). |
| O7 | **The cost warning is Design only** (A1). A site expense's cost is always what was paid for it. An Execution site's profit is watched by the profit floor instead. |
| O8 | **Auto-archive doesn't wait for payment**, but an archived project still owed money stays in the "finished but still owed" follow-up. |
| O9 | **Overtime of work past midnight counts on the day it started**, as pay does. |
| O10 | **Revenue always lands in a month**: with no priced cost it follows the hours logged, then the completion month. |
| O11 | **Every completion and archive finalises the project** (the backend's rule). The close-out's "Notify the contributors" switch is gone: `notifyProject` decides. |
| O12 | **Projects have no members.** Anyone in the domain may work on any project; the unused member tables are dropped. |
| O13 | **Online means an open live connection**; last seen moves with use (at most every 5 minutes). |
| O14 | **No single sign-on in version 1**; the sign-in page no longer mentions it. |
| O15 | **A quiet stretch is 4 days without work**, everywhere. |
| O16 | **An expense's currency changes from a month**: the line ends and a new one takes over, so past months keep theirs. |
| O17 | **The company's address and website are settings**, for the letterhead. |
| O18 | **Money stays exact to the cent**: no tolerance for small balances. |

## Decided on 9 Nov 2026 (time off)

The client asked for time off requests. The full rules are in [time-off.md](time-off.md).

| # | Rule |
|---|---|
| T1 | **Only Design employees ask for time off** (`time_off:request`); any super admin decides (`time_off:decide`). Admins and super admins can't ask, since they are on a fixed salary and log no hours. |
| T2 | **A request is whole days, from tomorrow at the earliest and at most 6 months ahead,** with a required reason. It can span months and has no yearly allowance. It can't overlap the person's own pending or approved time off, nor days already excused by hand. Every calendar day counts as "off" (flag, hour block, alerts, meetings); pay and "days taken" count only the person's working days. |
| T3 | **The first decision wins.** A super admin approves it with pay or without, or declines it. Deciding locks the person, then the request, so two super admins deciding at once run one after the other and the second is told it was already decided. The employee can withdraw only while it is pending. A request still pending on its first day expires and the employee is told; the super admins are reminded the day before. |
| T4 | **Approved time off can be rejected until its last day.** Days before the rejection day stay time off, paid or unpaid as approved. The rejection day and the days after are normal work days, with the usual hours required (7h logged plus the 1h paid break in November 2026, 8h logged from 1 December 2026, decision 25). |
| T5 | **Time off pays as day excuses.** A paid day changes nothing on a salary and counts toward the overtime threshold; an unpaid day deducts the full paid day. *(Its hourly part, a normal paid day for hourly staff, went with hourly pay on 15 Nov 2026: decision 27.)* It is a company cost, never charged to a project. |
| T6 | **No hours while off.** No hours can be dated on a day of time off, and the person can't add, edit, move, delete or restore hours while off (both rules, `422`). Hours logged for them rather than by them (parked hours released when a department is added, blocked changes forced through) go through for days outside the time off, with no alert. |
| T7 | **The super admins are alerted** (a link to the People page filtered to the person) when someone on time off tries to log hours (at most once an hour) or uses the app (at most once a day). |
| T8 | **The department and the super admins get a heads-up** on the first day (never the person), and again if it is rejected while under way ("back at work today"). Only super admins and the employee see whether it is paid, the reason and the time-off activity; everyone else sees only that the person is off. |
| T9 | **No new meeting on a day off.** From approval, nobody can be added to a meeting on the person's days off, or have a meeting they attend moved onto them. Meetings they were already in stay. |
| T10 | **Excuses and time off don't overlap, both ways.** Time off can't be asked for or approved on an excused day, and the Salaries page can't excuse a day of approved time off, nor a month holding some whole. |
| T11 | **Leaving, moving out of Design or becoming an admin ends time off.** Pending requests are cancelled; approved time off stops that day, keeping the days already taken; the super admins are told. |
| T12 | **A Design admin needs a department**, like a Design employee, so a department's admins hear when its people are off. There is no backfill: an admin without one is asked for it on their next edit, and a role change can give one (`teamId`). |
| T13 | **Proton doesn't cover time off yet.** The write endpoints are listed as opened for the user; hours are still blocked for Proton, since it logs through the same service. |
| T14 | **Super admins correct approved time off** (decided 26 Nov 2026): its days and whether it is paid, coming up, under way or over, past days and closed months included. A reason is required (kept in the activity feed and sent to the employee). The new days can't touch the person's other time off, a day excused by hand, or add a day holding hours. |

## Decided for social media (3 Dec 2026)

The company asked for one place to plan and publish its posts. The full rules are in [social-media.md](social-media.md).

| # | Rule |
|---|---|
| S1 | **Social media is a service like the Website**: a `social` domain with no projects, clients or money, whose staff are admins only. Facebook and Instagram come first, straight through Meta's API, with one company access token set on the server and never kept in the database. |
| S2 | **Three permissions, limited to the area**: `social:view`, `social:manage` (the library, drafts, sending for approval) and `social:publish` (setting a time, publishing, the settings; held by super admins and given by hand). The figures have their own, `social_analytics:view`, which social media's staff and super admins hold. |
| S3 | **By hand, nothing reaches a platform without `social:publish`.** Approving a post is giving it its time or sending it: there is no separate approval. A scheduled post changed by someone who doesn't publish waits for approval again. *(Through Proton, see S11.)* |
| S4 | **Originals are kept, behind a setting.** A post's ready files and its library media leave storage 3 months after it went out (a setting), and so does library media nobody used in that time. The post itself stays, with its text, links and thumbnail. |
| S5 | **No register of clients' consent.** There is an optional letter asking a client's permission, to download or email. Nothing waits for its answer, no post is held because of it, and nothing of it is kept. |
| S6 | **Posting twice is the mistake guarded against.** A place is claimed before it is sent, each step the platform answers is saved at once, and a last step that got no answer is never sent again on its own: Instagram is asked what became of it, and for Facebook a person says. A scheduled post found more than an hour late isn't sent. |
| S7 | **Proton drafts through cards.** It reads the area, plans a campaign and writes drafts, in its own family (`Social`, off until switched on). It never sends a post out on the spot. It looks at library pictures only while the company lets Proton read files. *(Scheduling: S11.)* |
| S8 | **The figures are the platforms' own**, read once a day. A figure a platform didn't give is unknown, never zero, and Hourline adds no score or rate of its own. |
| S9 | **A post holds pictures, or one video.** A video goes out as a reel or a story, never as a feed post. Its file is made in the background, and a post waits for it rather than going out without it. |
| S10 | **Editing uses what is free.** Pictures are edited in the browser (Filerobot Image Editor). A video is cut by ffmpeg on the server from a small form: nothing free could be put in the page. |
| S11 | **Proton schedules when asked to, for anyone who drafts, with no card** (decided 7 Dec 2026), **and nothing it schedules goes out until someone who publishes approves it** (changed 8 Dec 2026). The area's own admins and the super admins are told at once; any of them approves the posts (giving them their time) or moves them back to drafts, one post or a whole campaign. A post nobody approves by its time doesn't go out. A post goes out no sooner than 30 minutes after it is scheduled this way, one person schedules at most 50 a day this way, the request has to be typed, and the post reads "scheduled through Proton by" whoever asked until it is approved. Pictures still being prepared don't stop it; approving checks the post in full. A post someone who publishes approved keeps its time. These are the only actions of Proton's that run without a confirmation. |
| S12 | **Before adding posts to a campaign that exists, Proton reads it and the posts of the last two months**, so the new ones show something new or repeat the kind that did well, never the same text or pictures (decided 7 Dec 2026). |
| S13 | **Social media's own staff hold Proton by default** (decided 7 Dec 2026), so "anyone who drafts" in S11 needs no grant by hand. It is the only permission outside their area they hold; the website's staff still hold none. No database change: the admin role already holds `proton:use`, and the rule that keeps a service's staff to their own area now lets this one through. |
| S14 | **Ads** (decided 8 Dec 2026): Facebook and Instagram ads for being seen, messages and leads. **Only super admins spend**: `social_ads:manage` and `social_leads:view` are theirs alone by default, given to others only by hand. Every boost is held to two caps (one boost, one month), and Proton's boost is a typed money card in the Money family. |
| S15 | **Ad spend is a company expense** (decided 8 Dec 2026): the company overview's Advertising line, each day at its rate. It is never put on a project, so Financials and project profit never change because of an ad. |
| S16 | **Leads come into Hourline** from the Page's instant forms; "Make a client" fills in the usual client form and links the lead to the client. A lead's details are shown only to holders of `social_leads:view`. |
| S17 | **Boost suggestions rank by the company's mark** (9 Dec 2026): the project types the company mostly gets (half by number of client projects of the last 3 years, half by agreed revenue), their usual size, and how a post did against the same platform's posts. A suggestion only; never a budget. |
| S18 | **Project types are a list super admins edit** in Settings (seeded: Villa, Apartment building, Apartment, Commercial, Hospitality, Interior, Landscape, Renovation, Other), with an optional area in m² on each project. |
| S19 | **Clients keep where they live and how they found us**, not their nationality or a bio: Meta targets ads by country, never by nationality, and a bio can't be counted. A client a lead is linked to gets the source `lead_ad`. |
| S20 | **Website enquiries are kept** (decided 11 Dec 2026): each contact-form message is stored beside its email, with the tags of the link its visitor arrived by, so a campaign can be followed to an enquiry and a client. Social media's admins and super admins see them (`social_enquiries:view`). One no client came of is deleted after 12 months; the website's privacy page says so. |
| S21 | **Higgsfield makes post media from library pictures** (decided 15 Dec 2026): a short video of a picture, a move from one picture to another, a picture in another light, a room furnished. Every prompt keeps the building exactly as it is. Imagined scenes of the company's own designs are allowed, as visualisations, and never captioned as built work. |
| S22 | **Any picture already in Hourline may be sent to Higgsfield** (decided 15 Dec 2026): consent was given when it was added. Higgsfield's copies are deleted once a job ends. |
| S23 | **Higgsfield spending is capped at $50 a calendar month** (decided 15 Dec 2026), a setting (`Social:Higgsfield:MonthlyCapUsd`), not a column. A job that would pass it is refused. Superseded in part by S27: the setting is now the default until a cap is set in the app. |
| S24 | **Higgsfield's prices show to whoever can make media** (`social:manage`) **and always to super admins** (decided 15 Dec 2026). |
| S25 | **Media made with AI carries Instagram's AI label by default** (decided 15 Dec 2026). A person can take it off; the post then carries a warning that Instagram may stop recommending it, and the profile if it happens often. Facebook has no such field. |
| S26 | **Proton and Higgsfield** (decided 15 Dec 2026): Proton proposes making media on a strong card in its **Social** family (`propose_social_media_make`), which shows the price and the month's spending and names the price to check, only when asked. A "Plan with Proton" run may spend on media within a limit set when it starts, counted against the month's cap: the person sees the month's rest and sets the limit (0 by default); Proton then makes media with no card in each campaign's first question (`make_social_media`, which works nowhere else), and the run waits for it before planning. |
| S27 | **Higgsfield's spending is followed and its cap set in the app** (decided 15 Dec 2026): a company page beside Proton's budget, for a new money permission `higgsfield_budget:manage` (super admins by default). The cap is kept in dated versions (`social_generation_caps`), applies from the month it is set in, and falls back to `Social:Higgsfield:MonthlyCapUsd`. Proton reads it and changes it on a typed card (`propose_higgsfield_cap`, Money family). What Higgsfield charged is a company expense, the overview's AI media line, never a project's. |
| S28 | **Your own prompt for Higgsfield** (decided 15 Dec 2026): beside the presets, a person may write the whole prompt (up to 1,000 characters), and Hourline always adds its line that keeps the building and no people, text or logos. Nothing is saved on its own: a person saves a prompt by choice, under a name unique within its recipe, for anyone in the area to pick again; whoever makes media may change or delete any saved prompt. Proton may write one, or use a saved one, on its make card, which shows it in full; a "Plan with Proton" run uses presets and saved prompts only. |

## Open questions

These have no decision yet. The schema doesn't depend on them.

1. **Break edge cases:** is the whole break paid after any in-hours minute? Should the 6-hour threshold be configurable? *(Only for days with a break: none from 1 December 2026, decision 25.)*

### Social media (4 Dec 2026)

Collected while the nine phases were built without the owner at hand. None is decided.

**Need a yes before their pull request is merged:**
1. **The image editor's library.** The client's phase 5 adds `react-filerobot-image-editor` at `5.0.0-beta.159` (with `react-konva`, `konva` and `styled-components`). Its build for React 19 is a beta, and the editor was never opened in a real browser, only in tests. The fallback is `react-advanced-cropper` with sliders of our own.
2. **A video's ready file has no status column.** It is a `social_renders` row whose `size_bytes` is 0 while the file is being made and -1 when it couldn't be made, so no column outside the approved plan was added. A real `status` column would be a small migration. Which?
3. **`social_assets.duration_ms`** arrived with phase 7. The plan listed a "length" for the library with phase 2.
4. **The client's CLAUDE.md** needs a few lines for the area. The wording has to be shown and approved first.

**Only real use can settle:**
5. **Meta was never called, and neither was R2.** Every call follows Meta's documentation and is tested against stand-ins. The first check is "Check connection" in Settings; the first real post should be one the owner approves, since Instagram's API can't delete a post.
6. **Instagram's limits:** 10 or 20 pictures in a post (`Social:Publishing:InstagramPictures`, 10), and 50 or 100 posts in 24 hours. Meta's own pages disagree.
7. **Reels and video stories:** Facebook's longest reel (`FacebookReelSeconds`, 90), whether the upload call needs the app-secret proof, and whether a Facebook reel's figures can be read at all.
8. **The names of the insight metrics** the company's Graph version still answers, and which token Instagram's calls need.
9. **The server's size.** A long video takes ffmpeg minutes on 2 vCPU, one at a time. Whether that is acceptable shows with the first real videos.

**Behaviour to decide:**
10. **Proton for social media's own staff.** They hold no Proton permission by default, so Proton in this area is for super admins and whoever is given it.
11. **A reviewer's note** on a post sent back lives only in the notification. Should the post keep it?
12. **The permission letter names no project of the system**, so it isn't noted on a project's activity, as the plan had it. Social media's staff can't see projects. Should it be tied to one for people who can?
13. **"Plan posts with Proton" buttons** aren't built: the app can't open Proton with a question already written. That needs a small change to Proton's panel.
14. **Pushes:** the phone app needs a `social` channel (they use `reminders` until then), and the web client has no page to mute a group of pushes.
15. **The composer has no "unsaved changes" guard.** No form in the app has one.
16. **"Check connection" doesn't prepare an unpublished post**, as the plan had it: that needs a hosted picture, so the first real post is the test.
17. **CI installs ffmpeg on one of its two test machines.** The one integration test that needs it skips on the other. Install it on both?

**Left out of version 1:**
18. **Video:** a cover on Facebook (it picks its own), a title in Arabic or Hebrew (refused rather than drawn backwards), an HDR video's colours (it comes out paler), sound of one's own, subtitles, and bringing a video in from a project's files.
19. **Project files other than pictures:** the pages of a PDF as pictures (it needs the `PDFtoImage` library, which wasn't added) and the pictures inside a PowerPoint or Word file.
20. **A play mark on lists.** The posts list, the calendar, a campaign's page and the Instagram grid show a video post's thumbnail like a picture's: the API's list rows don't say that a post holds a video. Only the post's own page marks it.
21. **Later, as planned:** straightening a building's vertical lines, other platforms, comments and messages.
