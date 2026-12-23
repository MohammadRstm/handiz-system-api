# Execution sites

What site staff and admins record on an Execution project, and how it is priced for the client. Execution projects themselves, their work price and supervision, and their cost, profit and margin are in [projects.md](projects.md); how the client is charged (work, supervision, TVA) is in [billing.md](billing.md#tva); how the work price is set, by BOQs, is in the section below. A project of a domain the caller can't see reads as `404`, and Design projects have none of this (`422 not_for_this_domain`). Meetings work on sites exactly as on Design projects (see [design.md](design.md#meetings)).

**A finalised project is locked.** Once a site is completed or archived, nobody (admins included) adds, changes or removes its site expenses until it is reopened (`422 project_locked`). Projects on hold stay open. This lock, and the rule that people change only what they recorded unless they hold the manage permission, are in `Business/Execution/SiteRules.cs`.

## Site expenses

Everything an Execution site spends, other than ground labour, is a site expense: materials bought, a contractor, equipment, fees. It is a **cost only**: no client price, no markup, nothing charged to the client (the price of the work is in the BOQs). It replaced the materials list, and for Execution it replaces the "project expense" too (see below).

| Method and path | Needs | Purpose |
|---|---|---|
| `GET /api/projects/{id}/site-expenses?type=&supplier=&addedById=&category=&accountLabelId=&from=&to=&search=&page=1&pageSize=30` | `project:view` | Newest recorded first, with totals, types, suppliers and who added them |
| `POST /api/projects/{id}/site-expenses` | `material:create` | `{ items: [{ name, quantity, unit, unitCost, amount, supplier, note, currency, spentOn, category, accountLabelId, clientRef }] }`, 1–100 at a time. Answers the expenses in request order |
| `PUT /api/projects/{id}/site-expenses/{expenseId}` | `material:create` (own) or `material:manage` (anyone's) | Replaces the same fields (without `clientRef`) |
| `DELETE /api/projects/{id}/site-expenses/{expenseId}` | `material:create` (own) or `material:manage` (anyone's) | Soft delete (`deleted_at`) |

**The old `/materials` paths are a temporary alias for the phone app.** `GET`, `POST`, `PUT` and `DELETE` on `/api/projects/{id}/materials` (and `/{id}`) are served by the same controller (`SiteExpensesController`) with the same shapes, so the phone keeps recording until it moves to `/site-expenses` in its own PR; then delete the second `[Route]` on the controller. A stray `clientPrice` in a phone batch is ignored (unknown JSON properties are skipped), and `PUT …/client-price` is gone on both paths (`404`). The permissions did not change: they keep the codes `material:create` and `material:manage`.

Rules (`Business/SiteExpenses/SiteExpenseRules.cs`):

- An expense needs an **item** (`name`, "Item" on screen) and a **cost**: quantity × unit cost when both are given, otherwise the total (`amount`). Quantity (3 decimals), unit and unit cost (4 decimals) are optional. A total that doesn't match quantity × unit cost sets the unit cost to total ÷ quantity. `supplier` is "Supplier / payee" on screen.
- **`currency`** is `USD` (the default) or `LBP`, **`spentOn`** is the day the money was spent (default today in the company time zone; between 2000 and 2100; not necessarily the day it was recorded), and **`category`** is `materials` (the default), `contractor`, `equipment`, `fees` or `other`. A change that leaves out any of the three keeps what the expense has. An expense in LBP needs an exchange rate in force on its `spentOn` (`422 exchange_rate_missing`, `ExchangeRateRules.CheckConvertible`, shared with Design project expenses): without one the site's money couldn't convert it, so it would never reach profit or the profit floor. Its activity events carry the `currency` in their payload, since their amount is in the expense's own currency, and a person's site records (`/api/me/site-records`) count it in dollars at that day's rate.
- **`accountLabelId`** files it under one of the company's [account labels](company.md). It must exist (`400 validation_failed` naming `items[i].accountLabelId`), and an archived label can't be newly picked (`422 account_label_archived`); an expense keeps an archived label it already has. A change sets the label to what it says, so leaving it out clears it. The response shows `accountLabel: { id, name }` or `null`.
- People change and remove only what they recorded; `material:manage` changes anyone's (`403 forbidden`). `canEdit` on each row says whether the caller may.
- An expense is a plain cost: it can be changed or removed while the site is open. The response has no client price, price source or markup, and the list no charge or default markup. Everyone who can see the project sees the costs (site staff type them).
- **Totals.** Amounts in different currencies are never added together: each totals block (`matching` covers everything the filters match, `all` the whole project) has the row `count`, `cost` (the rows in USD) and `byCurrency` (one total per currency, USD included). A type's `cost` is likewise its USD rows.
- **Filters.** `from` and `to` are days **spent** (`spentOn`), `category` and `accountLabelId` are exact. Types and suppliers are grouped by their text trimmed, with single spaces, in lower case (`type` and `supplier` filters take these keys); a type is labelled as most recently typed. The list is ordered by when the expense was recorded, newest first.
- Events keep their stored names: `material_added`, `material_updated`, `material_removed` (cost in the `amount` columns, subject type `material`) with the item's name in the payload. Older rows `material_priced` and `material_markup_set` stay in the feed as history; nothing writes them any more.
- Adding expenses sends one `materials_added` notification (the count in the payload; it reads "Expenses added" on a phone) to every active person who holds `material:manage` and can see the domain (super admins included), except the person who added them.
- **Sent twice.** The phone app records expenses offline and may send a batch again when its answer was lost. Each item can carry `clientRef`, a UUID the app gives the expense once. If the caller already added an expense with that ref, it is returned in the item's place: nothing is added, and no event or notification is sent. A batch whose items all exist changes nothing, and answers even on a site finalised since; one with new items follows the usual rules for those. A ref belongs to the person who added it (two people may use the same one), appears once in a batch, and is never reused on another site (`400`). The website sends none. An expense the phone recorded offline gets the day it is sent as its `spentOn` unless the phone names one.
- **The profit floor** guards adding and changing them (stored kinds `material_add` and `material_update`, said as "expense" in the blocked change's summary): see [projects.md](projects.md#profit-floor).

Site expenses feed the shared finance calculator (`Business/Finance/ProjectFinance.cs`) as the cost source `site_expense`: a cost is converted at the rate of the day it was **spent**, and one with no rate that day is listed as unconverted (`ProjectCostResponse.siteExpenses`, `unconverted[].source = "site_expense"`).

**Project expenses are Design's.** `POST /api/projects/{id}/expenses` on an Execution project is refused with `422 expense_execution_uses_site_expenses`; Design project expenses are unchanged (see [projects.md](projects.md#expenses)). The migration moved an Execution site's existing project expenses into site expenses: label to item, amount, currency, day, note, who recorded them (the project's owner when no one is recorded) and when, `deleted_at` kept; the categories became `contractor` for contractor, `equipment` for assets and hardware, `fees` for services and software, and `other` for travel and anything else.

## Ground labour

| Method and path | Needs | Purpose |
|---|---|---|
| `GET /api/projects/{id}/labour-weeks` | `project:view` | Every week from the project's first to the current one (or the one it was finalised in), newest first, reported or not, with the labour total |
| `GET /api/projects/{id}/labour-weeks/{weekStart}` | `project:view` | One week's days, or its `lumpSum` (then `days` is empty). A week not yet reported comes back filled in from the defaults, up to today (`isReported: false`). `version` is `"0"` until it is reported, then changes whenever it does |
| `PUT /api/projects/{id}/labour-weeks/{weekStart}` | `labour_report:create` (new or own weeks, on a site the caller oversees: otherwise `403 not_on_site_team`) or `labour_report:manage` (anyone's, any site) | `{ days: [{ date, workers, dailyPay }], note, expectedVersion }` or `{ lumpSum, note, expectedVersion }` submits the week, or replaces one already reported. `expectedVersion` is optional |
| `GET /api/projects/{id}/labour-defaults` | `project:view` | The defaults in force today and every change |
| `POST /api/projects/{id}/labour-defaults` | `labour_report:manage` (admins) | `{ workers, dailyPay }`, applying from today |

Rules (`Business/Labour/LabourRules.cs`):

- A **site week** runs Monday to Saturday; `weekStart` is its Monday (`400` otherwise). Sunday is never a labour day. Each day is a different day of the week (`400 labour_day_outside_week`) and no later than today (`400 labour_day_in_future`).
- Weeks can be reported from the project's first week to the current one (`422 labour_week_out_of_range`). There is one report per project and week; submitting it again replaces its days and keeps who first submitted it (the event records who changed it).
- A day costs **workers × daily pay**, in USD (labour is recorded without a currency). Ground labour is never billed to the client; it feeds the shared finance calculator as ground-labour cost, dated by each day.
- **One sum for the week** (decided 14 December 2026): a week can instead be reported as `lumpSum`, the whole week's ground labour in USD with no crew or day rate, and then no days (sending both is `400`). Only once the week is over, its Saturday come (`400 labour_week_not_over`). Its cost is split evenly over Monday to Saturday in whole cents, the cents left over on Saturday, so a week across a month end splits by its days in every period figure and report. A reported week switches between days and a sum by being submitted again, with the same rights; the note stays optional. Its `workerDays` in the list is null, and the projection keeps using the defaults.
- **Defaults** (the crew size and day rate new weeks start from) are admin-only and dated: a change applies from today, and a second change the same day replaces the first. An unreported week is filled in from the defaults in force on each of its days; before the first dated default, the first one applies. With no defaults, days start at zero. Weeks already reported keep their own numbers. An Execution project can be created with its first defaults (`labourDefaults` on `POST /api/projects`, needs `labour_report:manage`).
- People change only the weeks they submitted; `labour_report:manage` changes anyone's (`403 forbidden`). `canEdit` says whether the caller may. Everyone who can see the project sees workers and day rates.
- Events: `labour_week_submitted` and `labour_week_updated` (the week's total, and the previous one, in the amount columns) and `labour_defaults_set` (the daily pay in the amount columns, the crew sizes in the payload).
- Submitting or updating a week sends a `labour_week_submitted` notification to every active person who holds `labour_report:manage` and can see the domain (super admins included), except the person who did it.
- **Sent again, or after a change** (`Business/Labour/LabourResubmission.cs`). The phone app submits weeks offline and sends the `version` it loaded as `expectedVersion`:

  | Situation | Answer |
  |---|---|
  | The stored days (or sum) and note already equal the submission | `200` with the week: nothing saved, no event, no notification. The website gets this too, so an identical save no longer re-notifies the managers |
  | `expectedVersion` sent, the week changed since, and the days, sum or note differ | `409 labour_week_changed`; the app shows both and lets the person resend against the new version or keep theirs |
  | Otherwise (the website sends no version) | Saved as before |

  The version is the time of the week's last change in milliseconds; each change is recorded at least a millisecond after the previous one, so it always moves.

## BOQs and variation orders

A site's price is built line by line in bills of quantities (BOQs), not typed in. There are three kinds (`kind`):

- **`internal`**: a working draft written by an engineer or admin who holds `boq:create`, in either business. Never numbered, sent or agreed. It is private to its author until they submit it to the site (see [Internal drafts](#internal-drafts-private-and-submitted)).
- **`client`**: the BOQ the client is sent, as a PDF, as often as needed. It stays a draft until a super admin agrees it. One per project can be agreed (`422 boq_already_agreed`); the other client drafts stay drafts.
- **`vo`**: a variation order, a later change of price. It needs the client BOQ agreed first (`422 boq_not_agreed_yet`, even for a VO made before a withdrawal) and has a required `reason`. It is the only kind that can lower the price: negative rates, or a lower total.

BOQs exist only on Execution client projects. A project the caller can't see reads as `404`; any other project is `422 boq_execution_only`. Writes need the project open (`422 project_locked` once it is finalised, like the rest of a site's records).

| Method and path | Needs | Purpose |
|---|---|---|
| `GET /api/projects/{id}/boqs` | `boq:create`, `financial:view`, `project:pricing_manage` or `project:view` (the site's owner; the service decides) | `{ internal, client, vos, price }`, newest first. `internal` holds the caller's own drafts and the submitted drafts they may read (see below). Each summary has `submittedAt` and `changed`. `client`, `vos` and `price` are empty / `null` without `financial:view` or `project:pricing_manage` |
| `POST /api/projects/{id}/boqs` | `boq:create` (internal) or `project:pricing_manage` (client, vo) | `{ kind, title?, reason?, fromBoqId? }`. `fromBoqId` starts it with all the lines of a BOQ the caller can read on the same project. Numbers a client BOQ or VO. `201`, the BOQ |
| `GET /api/boqs/{boqId}` | as the list | The BOQ with its lines, totals and deliveries, and for an internal draft `submittedAt` and `changes` |
| `PUT /api/boqs/{boqId}` | `boq:create`, `project:pricing_manage` or `project:view` (the site's owner); the service decides who may write which BOQ | Saves the whole document: `{ title, reason?, adjustmentType, adjustmentValue?, lines: [{ id?, code?, description, quantity, wasteRate, unit?, rate }], updatedAt? }`. Lines are replaced in the order given; a line with an `id` keeps it, one left out is removed. `updatedAt` is the BOQ's as the editor loaded it (the web editor always sends it): if someone saved since, it is `409 boq_changed` and nothing is saved, so an older copy can't undo their changes |
| `POST /api/boqs/{boqId}/copy-lines` | as the save | `{ fromBoqId, lineIds? }` appends lines (all, or the ones named, in the source's order) of another BOQ of the project |
| `POST /api/boqs/{boqId}/duplicate` | `boq:create` (internal) or `project:pricing_manage` | A new draft of the same kind with the title plus " (copy)", the reason, the adjustment and the lines, and a new number. `201` |
| `DELETE /api/boqs/{boqId}` | as the save | Drafts only (`204`). Soft delete: what was sent stays on record. An internal draft is deleted only by its author, while it is private |
| `POST /api/boqs/{boqId}/submit` | `boq:create` (its author) | No body. Submits the author's private internal draft to the site. Returns the BOQ |
| `POST /api/boqs/{boqId}/withdraw-submission` | `boq:create` (its author) | No body. Takes a submitted draft back, private again. Returns the BOQ |
| `POST /api/boqs/{boqId}/keep` | `boq:create` (its author) | No body. Accepts what others changed in a submitted draft. Returns the BOQ |
| `GET /api/boq-sites` | `boq:create` | The sites an author writes for: Execution's active client sites, by title, as `{ id, title, location, status }` |
| `GET /api/boq-sites/{id}` | `boq:create` | One of those sites. Any other project reads as `404` |
| `POST /api/boqs/{boqId}/agree` | `project:pricing_manage` | No body. Locks the BOQ and sets the work price |
| `POST /api/boqs/{boqId}/withdraw-agreement` | `project:pricing_manage` | `{ reason }`. Returns it to draft and takes it out of the work price |
| `GET /api/boqs/{boqId}/pdf` | `financial:view` or `project:pricing_manage` | A client BOQ or VO as a PDF (`bq-2026-001.pdf`, `vo-2026-001.pdf`). Downloading records nothing |
| `POST /api/boqs/{boqId}/email` | `project:pricing_manage` | `{ to, note? }` emails it to the client with its PDF attached and records an `email` delivery. If sending fails, nothing is recorded (`503 email_delivery_failed`) |
| `POST /api/boqs/{boqId}/deliveries` | `project:pricing_manage` | `{ channel: email \| whatsapp \| download, recipient?, note? }` records a send made outside Hourline. Repeatable |

Rules (`Business/Boqs/BoqRules.cs`, pure; the totals are recomputed from the lines on every save and never taken from the client):

- **A line** has a `nature` (`work`, the default, or `permit`), a `code` (optional, e.g. "2.1.1"), a `description`, an exact `quantity`, a `wasteRate` (a fraction, default 0), a `unit` and a `rate`. `finalQuantity` = quantity × (1 + waste), rounded to 2 decimals; the line total is `finalQuantity` × rate, rounded to cents. A BOQ has at most 1,000 lines. A negative rate is allowed only on a VO (`422 boq_negative_rate`).
- **Work and permits.** `subtotalUsd` is the work lines' totals and `permitsUsd` the permit lines'. Permits are charged as they are: never adjusted, and **no supervision and no TVA on them**. Their real cost goes in the site's expenses like any other.
- **Adjustment** of the work: `none`, `percent` (the value is a fraction from -0.99 to 1, e.g. -0.05) or `total` (the value is the new work total, not negative except on a VO). `adjustmentUsd` = subtotal × percent, or value − subtotal; `totalUsd` = subtotal + adjustment.
- **Supervision, TVA and the client's total** are shown with each BOQ at the project's rates as they are now: `supervisionUsd` = total × supervision rate, `tvaUsd` = total × TVA rate (never on supervision or permits), `clientTotalUsd` = total + supervision + TVA + permits.
- **Rights.** Internal drafts follow the next section. Client BOQs and VOs: every write (create, save, copy lines into, duplicate, delete, email, record a delivery, agree, withdraw) needs `project:pricing_manage`; reading them, the price summary and the PDF needs `financial:view` or `project:pricing_manage` (`403` otherwise). Both permissions are super-admin defaults; a super admin can grant `boq:create` to an admin or an employee, in either business, person by person.
- **Numbers** are `BQ-YYYY-NNN` (client) and `VO-YYYY-NNN`, one sequence per prefix and year, taken from `boq_sequences` under a row lock so a number is never handed out twice. Internal drafts have none. A duplicate takes the next number.
- **Agreed BOQs are locked** (`422 boq_locked`: no save, copy into, delete, or a second agree). Drafts stay editable after being sent; each delivery keeps the BOQ's total when it was sent.
- **Sending** (email or a recorded delivery) works on drafts and agreed BOQs, never on an internal draft (`422 boq_internal`) or an empty one (`422 boq_empty`). Agreeing an empty BOQ is `422 boq_empty` too.
- **The work price and the permits.** Agreeing or withdrawing recomputes `projects.project_fee` = the agreed client BOQ's total + the agreed VOs' totals, and `projects.permits_price` = their permits likewise (0 when nothing is agreed). It is the only way the price changes. It writes a payment-history row (the work price and the permits, new and previous) whose reason is the BOQ's number when agreeing, or the reason given when withdrawing, and a `project_fee_set` event when the work price moved and a `permits_set` event when the permits did (new and previous amount). Withdrawing the client BOQ while VOs are agreed on it is `422 boq_has_agreed_vos`; withdrawing a BOQ that is not agreed is `422 boq_not_agreed`. Agreeing or withdrawing a VO that would take the work price or the permits below nothing is refused (`422 boq_price_below_zero`). A site priced before BOQs existed keeps its typed-in work price (and the price summary shows it) until its first client BOQ is agreed, which replaces it. An internal draft's detail leaves out the site's rates and the client figures (`supervisionRate`, `supervisionUsd`, `tvaRate`, `tvaUsd`, `clientTotalUsd` are `null`) for a caller without `financial:view` or `project:pricing_manage`, and a withdrawal's reason is left out of the activity feed for whoever doesn't see money.
- **The profit floor** holds agreeing and withdrawing like any other change: a recompute that leaves the profit at zero or below is refused with `422 profit_floor` and a `blockedChangeId`, and the change is kept (kinds `boq_agree` and `boq_withdraw`) for someone who sees the money to force through or dismiss (see [finance.md](finance.md)). Only a lower price is held to it: a rise always passes, the first agreement included (the floor is off until a price is agreed), and withdrawing the whole price always needs forcing.
- **The PDF** shows the company header, the client and project, the number, date and title (a VO also its reason), then each work line's code, description, final quantity, unit, rate and total, the permit lines under their own **Permits** heading, and the subtotal, adjustment (when there is one), total, supervision (x%), TVA (y%), the permits (when there are any) and total to pay. With permits, the subtotal and total read "Work subtotal" and "Work total". It never shows the exact quantity or the waste. A draft is stamped DRAFT. See [documents.md](documents.md).
- Events (client BOQs and VOs; the number and kind in the payload, the total in the `amount` column): `boq_created`, `boq_sent` (and the channel), `boq_agreed`, `boq_agreement_withdrawn` (and the reason). An internal draft raises events only when it is submitted, withdrawn or kept (below). The only BOQ notifications are the two for internal drafts (`boq_submitted`, `boq_draft_edited`, below): the client portal does not show BOQs, so they reach the client as a PDF. Proton submits, withdraws and keeps the user's own draft on a card (steps of `propose_boq`), with the rules below.

### Internal drafts: private and submitted

`boq:create` is a permission for both businesses, granted person by person (super admins hold it; nobody else by default). Holding it does not open Execution: `Constants/PermissionCatalog.cs` no longer limits it to a domain.

**Reaching a site.** A holder who does not see Execution reaches only Execution's active client sites (`BoqRules.IsAuthorSite`), and on them only the BOQs the rules below let them read. `GET /api/boq-sites` and `/api/boq-sites/{id}` list those sites with just a name, a location and a status. On such a site the BOQ endpoints accept the holder, and the service filters what they read. The site's owner reaches the list, get and save through the `project:view` attribute, and the service decides what they may do (`BoqRules.Caller.IsSiteOwner`). A caller who holds none of `boq:create`, `financial:view` and `project:pricing_manage` and is not the owner gets `403`.

**Who does what with an internal draft.**

| | Private (`submittedAt` is null) | Submitted |
|---|---|---|
| Read | its author | its author, holders of `project:pricing_manage`, the site's owner |
| Write | its author | holders of `project:pricing_manage`, the site's owner; its author only reads (`403`) |
| Delete | its author | nobody: the author withdraws it first |

A draft the caller may not read is `404`, so another person's private draft does not exist for them, and neither does a submitted one for an admin who is neither a pricing manager nor the owner.

**Submit, withdraw, keep.** These are the author's alone (a draft that is not theirs is `404`), on an internal draft, and need the project open.

- `submit` sets `submitted_at` and stores a copy of the lines as `submitted_lines`. It needs an internal draft (`422 boq_not_internal`) that is private (`422 boq_already_submitted`) and has at least one line (`422 boq_empty`).
- `withdraw-submission` clears both columns, so the draft is private again and the author can change it. A draft that is not submitted is `422 boq_not_submitted`.
- `keep` replaces the stored copy with the current lines, accepting the changes. A draft that is not submitted is `422 boq_not_submitted`.

**Changes.** While a draft is submitted, `BoqRules.Changes` compares its lines with the stored copy, matching lines by id. A summary has `changed` (true when something differs) and the detail has `changes`, a list of `{ kind, lineId, description, fields }`:

- `added`: a line that was not in the copy;
- `removed`: a line that was; `lineId` is null and the description is the old one;
- `changed`: a line with a different `code`, `description`, `quantity`, `wasteRate`, `unit`, `rate` or `nature`; `fields` lists each as `{ field, before, after }`, as typed.

`changes` is `null` when the draft is private or no copy was kept (a draft submitted by the migration), and empty when nothing differs.

**Notifications and events.** Submitting sends `boq_submitted` to Execution's pricing managers and the site's owner. A save of a submitted draft by someone other than its author sends the author `boq_draft_edited`: company-level, so an author who does not see Execution still gets it, and one rolling notification per draft (digest `boq-edited:{id}`). Both are in [notifications.md](notifications.md). Submitting, withdrawing and keeping record the activity events `boq_submitted`, `boq_submission_withdrawn` and `boq_changes_kept` (the title in the payload, and the number of lines when submitting), in the Billing group.

**Migration.** `BoqAuthors` (10 Nov 2026) adds `submitted_at` and `submitted_lines`, makes `boq:create` a company permission (`domain_code` NULL), and counts every existing internal draft as submitted (`submitted_at = created_at`, no copy, so nothing shows as changed). See [database.md](database.md).

Client statements, which listed materials supplied and froze their prices, are gone: nothing is in production, so their tables went with no data migration. A site expense is a plain cost.

## Site staff and daily logs

Site staff are Execution employees. They log no hours, so their pay is a fixed salary: a company cost in the company overview, like admins', never a site's ([company.md](company.md)). They record no site expenses by default (`material:create` is no longer an employee default; admins record them, or someone given the permission), and on the sites they oversee they report ground labour and write daily logs.

**Who oversees a site** (`project_staff`):
- `POST /api/projects` for an Execution site takes optional `staffIds`: each an active Execution employee, each once (`400 staffIds`). A site can be created with none and get its staff when it needs them; until then nobody writes its daily logs. A Design project takes none.
- `PUT /api/projects/{id}/staff` (`project:edit`) `{ staffIds }` replaces the list (none to 50). Someone taken off keeps their row with `removedAt`, so their past records still say who they were; put back, the same row is used again.
- The project shows them as `staff` (everyone, in the order they were put on) and as its `team` (the first 5 and the count), Execution only.
- Sites that existed before got, as their staff, the Execution employees who had recorded their expenses or labour.

**Daily logs** (`site_logs`): one thing noted on a day ("the concrete arrived with 3 bags missing"), in words, as a voice note, with photos, or any of them together. A day can have many, each its own; the writer changes one only on the company day it was written (`422 site_log_locked`), and none is deleted: losses are analysed from them later.

| Method and path | Needs | Purpose |
|---|---|---|
| `POST /api/projects/{id}/site-logs` | `site_log:create`, on a site the caller oversees (`403 not_on_site_team`), while it is open | `{ body, voiceFileId, photoIds }`: `body` at most 2000 characters, saved trimmed; `voiceFileId` is the writer's own upload from `POST /api/files/voice`, or null; `photoIds` the writer's own pictures from `POST /api/files`, up to 10, or none |
| `PUT /api/site-logs/{id}` | `site_log:create`, the writer, on the day | `{ body, voiceFileId, photoIds }`. `photoIds` left out keeps the photos; given, it is what the log has. Someone else's log reads as `404` |
| `GET /api/me/site-logs?projectId=&from=&to=&search=&page=&pageSize=` | `site_log:create` | The caller's logs, newest first. Days are company days, both inclusive; `search` matches the log or the site's title |
| `GET /api/site-logs?userId=&projectId=&from=&to=&search=&page=&pageSize=` | `site_log:view_all` (Execution admins) | Everyone's logs on sites the caller can see |
| `GET /api/me/sites` | `site_log:create` or `labour_report:create` | The sites the caller oversees, newest assignment first |

Each log is `{ id, project: { id, title }, person: { id, name }, body, voiceNote, photos, voiceTranscript, createdAt, updatedAt, canEdit }`.

**Voice notes on logs** ([files.md](files.md#voice-notes)):
- **Words, voice or photos.** A log needs words, a voice note or a photo: an empty or blank `body` with no `voiceFileId` and no `photoIds` is `400` on `body` ("Write what happened, record a voice note or add a photo."). A log without words keeps `body` as an empty string.
- **`voiceFileId`** must be the caller's own upload (someone else's reads as `404`, "File not found."), an audio file (`422 file_type_not_allowed`, "A voice note must be a recording.") and not attached anywhere else (`422 file_in_use`).
- **Changing a log.** `voiceFileId: null` removes the voice note, the same id keeps it, a new id replaces it. A removed or replaced file is attached to nothing any more, so the cleanup job deletes it later.
- **`voiceNote`** is the `FileResponse` of the recording (`kind: "audio"`), or null. Lists include it, loaded for the whole page in one query. It is played through `GET /api/files/{id}`, by the log's writer and by holders of `site_log:view_all` who can see Execution; anyone else gets `404`.

**Photos on logs** (15 Dec 2026, `site_log_photos`):
- **Up to 10**, in the order given (`photos`, each a `FileResponse`), each the writer's own unused picture (`404` for someone else's, `422 file_type_not_allowed` for anything but a photo, `422 file_in_use` once attached), each once (`400` on `photoIds`).
- **Changing a log.** `photoIds` left out keeps them; a list is what the log has from then on (an empty one drops them all). A dropped photo is attached to nothing any more, so the cleanup job deletes it later. Lists load every log's photos for the page in one query.
- **Who opens them:** as for the voice note, the writer and holders of `site_log:view_all` who see Execution ([files.md](files.md)).

**Voice notes in words** (15 Dec 2026): a voice note can be written out (`voiceTranscript`), so admins read it at a glance and Proton can use it.
- **Off until the company turns it on** (`PUT /api/company/voice-transcripts`, `company_settings:manage`; `voiceTranscripts` on the settings, [company.md](company.md)), because each recording is sent to OpenAI, the transcription provider, with the key Proton's voice uses (`Proton:Voice:ApiKey`). Only the recording is sent, under a name of its own: no person, site or words.
- **In the background** (`Jobs/VoiceTranscriptWorker.cs`, `VoiceTranscriptRunner`): woken when a log gets a voice note or the switch is turned on, and every 10 minutes otherwise. One at a time, the oldest first, only logs written in the last `Proton:Voice:TranscriptMaxAgeDays` (7) days, so turning it on picks up the last week. The words are kept on the log (`site_logs.voice_transcript`, up to 20,000 characters, with `voice_transcribed_at`).
- **A changed voice note** drops the old words and is written out again; one changed while it is being written out keeps no words of the old one.
- **Failures.** A recording the provider refuses is given up on (`voice_transcribed_at` set, no words), so it doesn't hold up the others; a busy or unreachable provider is left alone for 5 minutes and tried again. Nothing about the request is logged but its status.
- **Search** (`search=`) matches the words too.

- Proton's `list_site_logs` and `list_my_site_logs` show each log's voice note transcript (`voice_transcript`, which may mishear: it says so) and how many photos it has; without a transcript Proton can't listen to the voice note. `look_at_site_photos` lets it look at up to six photos ([proton.md](proton.md#knowing-the-work-15-december-2026)).
- Proton writes the user's own log for today and corrects it on its day (`propose_site_log`, the same rules), and changes a site's staff (`propose_site_staff`), each on a card.

## Supplier orders

Orders the company sends to suppliers (طلبية), drafted by Execution employees and kept under an Execution project
(decided 22 December 2026). **An order is a paper only:** nothing in it touches the project's money, costs, profit or
activity, and it has nothing to do with BOQs. A project can keep any number of them. Proton doesn't read or write them
(the owner left it out).

| Method and path | Needs | Purpose |
|---|---|---|
| `GET /api/supplier-orders/projects` | `supplier_order:create` or `supplier_order:manage` | Execution's projects, newest first, as `{ id, title, code, location, status, isOpen, icon, tint, photoFileId }`: the places orders are kept, with how each looks (its tile, or its photo). Only open ones take new orders or changes |
| `GET /api/supplier-orders?projectId=&search=&page=1&pageSize=25` | as above | The caller's orders (everyone's with `supplier_order:manage`), newest made first, without their content. `search` matches the number, the supplier, or the project's title or code. On a project with two or more of them, the order changed most recently (of those changed since they were made) has `lastEdited: true`; a project's only order never has. Each order's `project` carries the same look as the projects list, for its tile |
| `GET /api/supplier-orders/{id}` | as above | The whole order with its totals and the amount in words |
| `POST /api/projects/{id}/supplier-orders` | `supplier_order:create` | `{ currency?, orderDate? }` (USD and today by default). Starts with the company's usual fields and columns, no rows, and the year's next number. `201` |
| `PUT /api/supplier-orders/{id}` | as the list; the service decides whose | `{ currency, orderDate, content, updatedAt?, supplierName? }` saves the whole order; the supplier is optional. `updatedAt` is the order's as the editor loaded it: if someone saved since, it is `409 supplier_order_changed` and nothing is saved |
| `POST /api/supplier-orders/{id}/duplicate` | `supplier_order:create` | A new order of the caller's with the same supplier, currency, fields, columns and rows, dated today, with a new number. `201` |
| `DELETE /api/supplier-orders/{id}` | as the save | Soft delete (`deleted_at`). `204` |
| `GET /api/supplier-orders/rate?date=` | as the list | The company's LBP rate in force on a day (today by default): `{ date, lbpPerUsd, effectiveFrom }`, null without one. The editor uses it to show the other currency as an order is typed |
| `GET /api/supplier-orders/{id}/pdf` | as the list | The order as a PDF in Arabic and English (`po-2026-001.pdf`), made when asked for and never stored ([documents.md](documents.md)) |

Rules (`Business/Execution/SupplierOrderRules.cs`, the shape in `Validators/Execution/SupplierOrderValidators.cs`):

- **Who.** `supplier_order:create` is an Execution employee's and admin's default; `supplier_order:manage` an Execution
  admin's. Super admins hold both. Anyone holding the first writes orders on any Execution project, on its site staff or
  not. Each person reaches only their own orders; someone else's reads as `404`. The manage permission reaches, edits and
  deletes everyone's. `canEdit` says whether the caller may change an order now.
- **Closed with the project.** Once its project is completed or archived (or its revenue is locked), an order can't be
  made, changed, copied or deleted (`422 project_locked`), until it is reopened; it can still be read and printed. A
  Design project keeps none (`422 not_for_this_domain`).
- **Numbers** are `PO-YYYY-NNN`, one sequence a year for the whole company, taken from `supplier_order_sequences` under a
  row lock so a number is never handed out twice.
- **The supplier is optional** (owner, 22 December 2026): an order is made without one, and its writer may name one when
  saving it (`supplierName`, at most 200 characters; empty clears it). The order shows it as `supplierName` (`null` when
  there is none), the search matches it, a duplicate keeps it, and the PDF prints it only when there is one.
- **What is kept.** `supplier_orders` holds the fields that are listed and searched (project, number, currency, date,
  total, who made it, when) as columns, and the rest as one JSON document, `content`:
  - `fields`: the header's labelled values (`{ labelAr, labelEn, value, direction }`), up to 20. New orders start with
    Address, Phone, Reference and Account No.; any can be renamed, changed or taken out.
  - `columns`: the table's columns in order (`{ id, kind, labelAr, labelEn, direction, width }`), 1 to 20. A column is
    named in Arabic, English or both; `direction` is `rtl`, `ltr` or `auto`; `width` (0.5–12, to two
    decimals, so a column dragged wider moves smoothly) is its share of the table's width. `kind` is `text` or `number` (free columns), or `quantity`, `unit_price`, `discount` or `amount`. Every order has
    exactly one quantity, unit price and amount column: they can be renamed and moved, never removed. The discount
    column is optional. New orders start with the paper's columns: Product Code, Description, Filling, Box, Part,
    Quantity, Unit Price, Discount % and Amount.
  - `rows` (up to 500): `{ quantity, unitPrice, discount, amount, cells }`, where `cells` holds the free columns' values
    by column id (a number column's must be a number). Empty cells are dropped.
  - `tax` and `discount` on the whole order, as amounts, and an optional `note`.
- **The amounts.** A row's amount is quantity × unit price × (1 − discount %) when its quantity and unit price are both
  given, rounded to cents (whole pounds in LBP), and saved so; otherwise the amount typed in, which is then required
  (`400` on `content.rows[i].amount`). The totals: the **item count** is the quantities added up (the paper's
  "عدد الأصناف"), the **sum** the rows' amounts, and the **total** the sum plus tax less the discount (never below
  nothing, `400` on `content.discount`).
- **Currencies.** An order is in `USD` or `LBP`, never both. Its total is also shown in the other currency at the
  company's LBP rate in force on its date (`totals.otherTotal`, with `lbpPerUsd` and `rateFrom`), or not at all without
  a rate: the order still saves. Nothing is stored in the other currency.
- **The amount in words** (`Business/Execution/AmountInWords.cs`): in Arabic ("فقط ثمانمائة وتسعة وسبعون دولار أمريكي لا
  غير") and English ("Eight hundred seventy-nine US dollars only"), with the cents of a dollar amount.
- A deleted project takes its orders with it ([projects.md](projects.md)).

## Site staff views

| Method and path | Needs | Purpose |
|---|---|---|
| `GET /api/projects/site-summary?ids=1&ids=2` | `project:view` | One card per site among the ids (1–100, typically a page of the project list): expense count and cost (the JSON keeps `materialCount` and `materialCost`), reported weeks, ground labour, and when the caller last recorded something there. Projects the caller can't see and Design projects are left out |
| `GET /api/me/site-records` | `material:create`, `material:manage`, `labour_report:create` or `labour_report:manage` | What the caller recorded |
| `GET /api/employees/{userId}/site-records` | `employee:view` | What someone recorded. People of a domain the caller can't see read as `404` |

- **Cards:** site expense cost and ground labour come from the shared finance calculator (in USD).
- **Records** (`Business/Execution/SiteRecords.cs`): the site expenses a person added (kept as `materials` in the JSON, dated by when they were added, not by the day spent) and the labour weeks they submitted (dated by when they were submitted, valued at the week's total), on sites the caller can see. The response has the totals, this calendar quarter's value, the days with anything recorded, the last 16 weeks (oldest first, ending with the current one), a row per site (most recently recorded first) and the 20 latest records.
- **Proton** reads them as counts (`get_site_records`, `get_my_site_records`): what was recorded, where and when, without the amounts, since a row about one person never carries money; it reads a site's money week by week with `get_site_money_timeline`.

## Site staff workload

The Workload page (`GET /api/reports/workload/execution`, `report:view`) reads each site staff member from the sites
they oversee: 4 or more active sites is overloaded on its own, 3 a sign; a requirement past its deadline, 3 or more due
in the next 2 weeks, or 2 or more of their sites due (target date) in the next 2 weeks are signs too; at most one
active site and nothing due shows room. Sites on hold are listed, never counted. Site staff log no hours, so there is
no pace or overtime, and daily logs, labour and site expenses say nothing about anyone's load. The rules and levels are
Design's ([design.md](design.md#workload)); Proton reads it with `analyze_team_workload`.

## Site money

A site's money (received, cost by source, site cash profit as `cashProfit`, expected profit as `profit`, owed or paid ahead) is on `GET /api/projects/{id}` for callers with `financial:view`, from the shared finance calculator. Over time:

| Method and path | Needs | Purpose |
|---|---|---|
| `GET /api/projects/{id}/site-money/timeline` | `financial:view` | Cash week by week, and when profit would reach zero |

- **Weeks** run Monday to Sunday, from the project's first week to the current one (or the one it was finalised in). Each has what was received, spent and paid in ground labour up to its end, the profit so far (received − spent), and what that week added in payments and ground labour. They come from the finance calculator (`ProjectFinance.CashByWeek`): costs on their day at that day's rate, payments by the day received.
- **Projection** (`LabourRules.ProjectZero`): at today's labour defaults (workers × daily pay a working day), how many working days (Monday to Saturday, from tomorrow) until site cash profit reaches zero, and until expected profit would, once the client has paid everything agreed. `state` is `done` for a finalised site, `losing` when site cash profit is already below zero, `no_defaults` without a crew and day rate, otherwise `ok`. It assumes the crew, their pay and the money received stay as they are, and no new materials.

## Pocket money

Money super admins set aside from Execution sites, and pay back to sites that run short. It replaced the Execution
box, which pooled every client payment automatically; the box never reached production and is gone, migration and
all.

Its ledger is `pocket_entries`: one row per movement, never edited, signed from the pocket's side. Its balance is the
sum of the rows. A `contribution` is positive and a `payout` is negative. Sites ask for money in `pocket_requests`.

| Method and path | Needs | Purpose |
|---|---|---|
| `GET /api/execution/pocket` | `financial:view`, Execution visible | Balance, totals in and out, and the requests waiting for a decision (each with what it suggests today) |
| `GET /api/execution/pocket/entries?kind=&projectId=&from=&to=&search=` | `financial:view` | Movements, newest first. `kind=contribution` is what came in and `kind=payout` is what went out. Days are company days, both inclusive. The search matches words of the site's title, the note or the maker's name. |
| `POST /api/execution/pocket/contributions` | `financial:view` | Moves `{ projectId, amount, note? }` from a site into the pocket |
| `POST /api/execution/pocket/requests` | `financial:view` | Asks for money for a site: `{ projectId, note? }` |
| `POST /api/execution/pocket/requests/{id}/approve` | `financial:view` | Pays `{ amount, note? }` to the site |
| `POST /api/execution/pocket/requests/{id}/deny` | `financial:view` | `{ note? }` |

- **A site's money** here is its profit on its agreed amount (the work price plus supervision, plus the permits). Pocket money changes
  a site's **profit**, never what the client owes:
  - a contribution lowers it and a payout raises it;
  - both show on the project as `money.toPocket` and `money.fromPocket`, and in its [account figures](#account-figures);
  - both count in its site cash profit (received − cost − to the pocket + from it, all time) and in its weekly cash on the day they moved, never in a period's profit on Financials or the company overview.
- **In:**
  - Only by hand, for an Execution client site.
  - Never so much that the site's profit reaches zero (`422 pocket_would_empty_site`).
  - The site is locked while its profit is checked.
  - **Round-off:** a site's profit reads cleanly in whole thousands, so what is over the last one can follow it into the pocket (`PocketRules.RoundOff`: $243,459 gives $459, $4,900 gives $900; nothing when it is already round or under a thousand). When a move leaves the profit off a whole thousand, whoever sees Execution's money (the mover too) gets one rolling suggestion per site (`pocket_round_off`, key `pocket-round-off:{siteId}`, no amount in it). It opens the site's "Move to pocket money" form with the round-off filled in, worked out from the profit at that moment. Proton proposes the same move (`propose_pocket_contribution` with `round_off`).
- **Out:**
  - A site asks for money (`POST .../requests`); the system will also raise requests when a site gets close to zero.
  - A change that takes a site to 10% of its agreed amount or less raises a request by itself, with no requester and the note "Close to zero profit", unless one is pending already (see [projects.md](projects.md), "Profit floor").
  - The request suggests what brings the site back to a 10% margin (`PocketRules.TargetMargin`); a pending request shows that suggestion as it stands today. Whoever sees Execution's money is notified (`pocket_requested`).
  - A site has at most one pending request: asking again returns it.
  - A super admin approves the amount they choose, at most the balance (`422 pocket_short`), or denies it. Either way it is decided once (`422 pocket_request_decided`).
  - The request row is locked, and so is the pocket (`SELECT … FOR UPDATE` on `company_settings`), so a request is paid once and two payouts never spend the same balance.
  - Proton asks for a site (`propose_pocket_request`, no amount) and decides one request (`propose_pocket_decision`: approve with the amount the user gave, or deny), each on a card, in the Money family.

## Supervision taken

The company's supervision on a site is its work price × the supervision rate (default 10%). What the company takes of it out of the project account is recorded as it is taken. **It is not a cost**: it never changes the site's profit (so there is no profit floor), and it only lowers the cash left in the account and what is left to take. No more than is left of what is due can be taken (`400 validation_failed` on `amountUsd`). What is left can still go negative if the work price falls after some was taken (a withdrawn agreement or a negative VO); it then shows as over.

| Method and path | Needs | Purpose |
|---|---|---|
| `GET /api/projects/{id}/supervision-withdrawals` | `financial:view` | The site's withdrawals that were not removed, the latest day first (the one recorded last first on the same day): `[{ id, amountUsd, takenOn, note, createdBy: { id, name }, createdAt }]` |
| `POST /api/projects/{id}/supervision-withdrawals` | `payment:record` | `{ amountUsd, takenOn, note? }`. `201`, the withdrawal |
| `DELETE /api/supervision-withdrawals/{id}` | `payment:record` | Removes it (`204`). Soft delete: the row stays, marked `deleted_at`, and a second removal is `404` |

Rules (`Business/Execution/SupervisionRules.cs`):

- Only Execution client sites: any other project the caller can see is `422 not_for_this_domain`, and a project (or withdrawal) of a domain the caller can't see reads as `404`.
- `amountUsd` is more than zero with at most 2 decimals (up to 999,999,999,999.99); `takenOn` is a day between 2000 and 2100 and not in the future in the company time zone (`400 taken_date_in_future` naming `takenOn`); `note` is trimmed, at most 500 characters.
- A finalised site still takes them, and they can still be removed (the user's call): they are neither cost nor revenue, so nothing frozen moves, and the last of the supervision is often taken after the client's final payment.
- Reading needs `financial:view` and writing needs `payment:record`: neither implies the other.
- Events (money group, project and client set, the USD amount in the `amount` column, subject type `supervision_withdrawal`): `supervision_taken` (the day and the note in the payload) and `supervision_withdrawal_removed`. Without `financial:view` the feed shows neither the amount nor the payload.
- Proton records and removes them on a card (`propose_supervision_taken`, in the Money family); `get_site_account` lists each one with its id.

## Account figures

| Method and path | Needs | Purpose |
|---|---|---|
| `GET /api/projects/{id}/account-figures` | `financial:view` | An Execution client site's account (`AccountFiguresResponse`). Any other project the caller can see is `422 not_for_this_domain`; a domain the caller can't see reads as `404` |

Everything is USD. Costs, profit, the price and the pocket money's moves come from the shared finance calculator (`IProjectFinanceService`, see [finance.md](finance.md)), so they equal the project's own `money`; `Business/Execution/AccountFiguresRules.cs` (pure) only arranges them with the payments and site expenses by label.

```
{ workUsd, permitsUsd, supervisionRate, supervisionUsd, tvaRate, tvaUsd, clientTotalUsd,
  receivedUsd, restToPayUsd,
  costs: { siteExpensesUsd, groundLabourUsd, staffUsd, otherUsd, totalUsd },
  profitUsd,
  supervision: { dueUsd, takenUsd, leftUsd },
  pocket: { movedToPocketUsd, paidByPocketUsd },
  cashInAccountUsd,
  byLabel: [{ accountLabel: { id, name } | null, receivedUsd, spentUsd, otherUsd, restUsd }],
  byCategory: [{ category, spentUsd }],
  byPayee: [{ payee: string | null, spentUsd, splits: [{ category, accountLabelId, spentUsd }] }],
  unconverted: [{ source, currency, amount }] }
```

- **Price.** `workUsd` is the work price (`projects.project_fee`), `permitsUsd` the agreed permits (`projects.permits_price`), `supervisionUsd` = work × `supervisionRate`, `tvaUsd` = work × `tvaRate` (never on supervision or permits), `clientTotalUsd` = work + supervision + TVA + permits. They are the money response's `projectFee`, `permitsUsd`, `supervisionUsd` and `revenueWithTva`.
- **Received.** `receivedUsd` is every live payment (TVA included; voided ones are left out). `restToPayUsd` = client total − received, **below zero when the client has paid ahead**.
- **Costs** are the project's own cost figures (`ProjectCostResponse`), so they match `money.cost`: `siteExpensesUsd`, `groundLabourUsd`, `staffUsd` (employees' labour, the cost's `labour`; site staff are paid monthly and log no hours, so it is normally 0), `otherUsd` (project expenses, the cost's `expenses`; a site records its costs as site expenses, so it is 0) and `totalUsd`. `profitUsd` is the project's profit figure, with the pocket money counted.
- **Supervision.** `dueUsd` = `supervisionUsd`, `takenUsd` is the withdrawals that were not removed, `leftUsd` = due − taken, **negative when more was taken than is due**.
- **Pocket.** `movedToPocketUsd` and `paidByPocketUsd`: what was moved from the site into the pocket money, and what it paid back.
- **`cashInAccountUsd`** = received − `costs.totalUsd` − supervision taken − moved to the pocket + paid by it. The pocket's moves count because the money physically left or entered the account. It is gross: the TVA a client paid is in the account too, and can go below zero.
- **`byLabel`** has one row for each account label with a live payment or a site expense (archived labels too), in the labels' order, then **always** the unlabelled row last (`accountLabel: null`). On a label's row, `receivedUsd` is the payments filed under it, `spentUsd` the site expenses filed under it, and `otherUsd` is 0. The unlabelled row's `spentUsd` is every cost no label holds (unlabelled site expenses, ground labour, staff and other costs) and its `otherUsd` is supervision taken + moved to the pocket − paid by it. `restUsd` = received − spent − other. **The rows always add up to `cashInAccountUsd`** (`receivedUsd`, and the cost, as well): the unlabelled row is worked out as the remainder, and the rule is covered by unit and integration tests.
- **`byCategory`** and **`byPayee`** break down site expenses only, largest first. Categories are `materials`, `contractor`, `equipment`, `fees` and `other`, and categories with the same spend keep that order. A payee is a site expense's `supplier` grouped by its text trimmed, with single spaces, in lower case, shown as it was last typed; expenses with no supplier are one row with `payee: null` (the client shows "No payee"), last among equal totals. Each payee carries `splits`, what was spent with it by category and account label (`accountLabelId` null for none), largest first, so the client can filter the payees by category or label.
- **No rate.** Site expenses are converted at the rate of the day they were spent. One with no rate that day is left out of every sum above and listed in `unconverted` in its own currency, as the project's cost lists it (`unconverted` is exactly `money.cost.unconverted`, with `source` such as `site_expense`).
- A site with nothing recorded answers zeros and the single unlabelled row.
