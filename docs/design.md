# Design work

Features of the Design domain: domain settings, work entries, comments, meetings, and the work views and reports built on them. Most of these endpoints need a Design-only permission (such as `work_entry:view_all`), so a caller without it, for example an Execution admin, gets `403` before any record is looked up. A caller who holds the permission but asks for a record of a domain they can't see gets `404`.

## Domain settings

| Method and path | Needs | Purpose |
|---|---|---|
| `GET /api/domain-settings/{domain}` | Signed in, able to see the domain | The domain's time-tracking and notification rules. Employees read them too |
| `PUT /api/domain-settings/{domain}` | `domain_settings:manage` | Replaces every setting |

- No rows are seeded. Until a domain's admins first save, `GET` returns the defaults with `updatedAt: null`.
- Every save writes `domain_settings_updated`.

| Setting | Default | Values | Effect |
|---|---|---|---|
| `editWindow` | `one_day` | `none`, `one_day`, `seven_days`, `unlimited` | How long after it was logged an entry may be edited, deleted or restored |
| `allowOverlap` | `false` | | Whether a person's entries may overlap |
| `allowFutureEntries` | `false` | | Whether an entry may end after now |
| `requireDescription` | `true` | | Whether an entry needs a description |
| `timerEnabled` | `true` | | Shown by the client (the timer runs in the client) |
| `logReminder` | `true` | | Shown by the client (the afternoon reminder) |
| `notifyEntry` | `all` | `all`, `long` (3 hours or more), `digest`, `off` | Notifications to admins when work is logged |
| `notifyIdle` | `true` | | Whether the dashboard flags projects with no work for 7 days, and their owners and managers get a `project_idle` notification (see [notifications.md](notifications.md)) |
| `notifyProject` | `true` | | Whether the domain's people hear about new projects, status changes and added requirements (see [notifications.md](notifications.md)) |
| `weeklySummary` | `true` | | Whether everyone who logs work gets last week's `weekly_summary` on the first day of the week |
| `autoArchive` | `false` | | Archives completed projects nothing has happened on for 90 days (see [projects.md](projects.md), "Status") |
| `holdLogging` | `false` | | Whether work may still be logged on a project on hold |

## Work entries

| Method and path | Needs | Purpose |
|---|---|---|
| `POST /api/work-entries` | `work_entry:create` | Logs the caller's work: `{ projectId, description, startedAt, endedAt, attachmentFileId, moves }`. Returns `201` |
| `PUT /api/work-entries/{id}` | `work_entry:create` | Replaces project, description, times and attachment of one of the caller's entries |
| `DELETE /api/work-entries/{id}` | `work_entry:create` | Soft delete (`deleted_at`). Returns `204` |
| `POST /api/work-entries/{id}/restore` | `work_entry:create` | Undoes a delete |
| `GET /api/work-entries?from=&to=&projectId=&userId=&clientId=&search=&page=1&pageSize=25` | `work_entry:view_all` | Everyone's Design entries, newest first |
| `GET /api/me/work-entries?from=&to=&projectId=&search=&page=1&pageSize=25` | `work_entry:view_own` | The caller's entries, newest first |
| `GET /api/work-entries/export?from=&to=&projectId=&userId=&clientId=&search=` | `work_entry:view_all` | The matching entries as a CSV timesheet (below) |
| `PUT /api/work-entries/{id}/scope` | `work_entry:view_all` | `{ outsideScope }`: an admin's correction of whether anyone's entry is outside the project's original scope (see "Outside the original scope") |
| `GET /api/work-entries/{id}` | `work_entry:view_all`, or `work_entry:view_own` for your own | The entry, its comments, and the same person's other entries on the project that day |

People log, edit, delete and restore only their **own** entries; anyone else's reads as `404`, whatever the caller may view. The rules are in `Business/WorkEntries/WorkEntryRules.cs`:

- **Projects:** Design only (`422 not_for_this_domain`). A project accepts work while it is active, or on hold when `holdLogging` is on (`422 project_not_accepting_work`). Completed and archived projects never do.
- **Times** are UTC instants in whole minutes; a time without an offset is read as UTC. An entry is 5 minutes to 16 hours long (`400`). It belongs to the company-time-zone day it starts on, and may run past midnight.
- **Future:** an entry may not end after now unless `allowFutureEntries` is on (`422 entry_in_future`).
- **Description:** required while `requireDescription` is on (`400 description_required`). At most 2000 characters.
- **Overlap:** a person's entries may not overlap, unless `allowOverlap` is on (`422 entry_overlaps`). Back-to-back entries are fine. Each change locks the person's user row, so two simultaneous changes are checked one after the other.
- **Changing an entry** (edit, delete, restore) is allowed within the edit window, counted from when it was logged (edits don't extend it), and only while its project still accepts work (`422 edit_window_closed`, `422 project_not_accepting_work`). Responses carry `canEdit` for the caller.
- **Time off** (26 Nov 2026): while someone is off they log, change and remove hours on every other day as always. Hours they put on a day of their own time off (a new entry, or an edit or move onto one) wait for a super admin's approval (`422 time_off_hours_held`), who approves them as overtime or as normal hours, or turns them down; an entry already on a day off then changes freely. Hours logged for the person rather than by them (released after a department was added, or a blocked change forced through) are refused on a day off unless approved (`422 time_off_day`). See [time-off.md](time-off.md), "Hours and time off". A company holiday they work counts as such a day off (2 Dec 2026, [company.md](company.md#company-holidays)).
- **Past months never change.** Work that starts before the current company month (before the 1st, company time zone) can't be logged, edited, moved, deleted or restored, by anyone (`422 month_closed`). The month just ended stays open through the 1st, so work from its last evening can still be logged after midnight (`WorkEntryRules.OpenFrom`). An edit or a timeline move is refused when either the entry's current start or its new one is in a closed month. Excusing hours is how a closed month is corrected, unless a super admin reopens it (below). `canEdit` is false for such entries. The known exception is pay: a pay change dated back into a closed month still changes that month's salary.
- **Reopened months** (23 Nov 2026, `Business/WorkEntries/ReopenRules.cs`). A super admin (`company_settings:manage`) opens any closed month again until a day, today or later: `PUT /api/reopened-months/{yyyy-MM}` with `{ openUntil, note }` (`400 month_not_closed` for the open month, `400 reopen_until_in_past`); doing it again moves the day. `DELETE` locks it now. `GET /api/reopened-months` (anyone signed in) lists the ones open today. While a month is open, people log, change and remove their own work in it with no approval, under every other rule (edit window, overlaps, the project taking work, departments); `canEdit` follows. It locks again by itself after its day. Design staff are told (`month_reopened`); the feed records `month_reopened` and `month_reopen_ended`. Salaries and project costs of that month change as the work comes in. Proton (15 Dec 2026) lists the reopened months (`list_reopened_months`) and reopens or locks one through `propose_reopen_month` (CompanyRules, strong): the day comes from the user, and reopening is typed with the month's name ([proton.md](proton.md)).
- **Work gives way to an excuse it replaces** (any month, `Business/Payroll/ExcuseTrim.cs`). When someone logs, their excuses of that month give way so nothing counts twice: a day excuse loses the days the work falls on (once those days have work within hours), and minute excuses lose only what the month's work within hours makes redundant past the whole month's required hours, oldest first, paid or not; overtime never counts against an excuse. The excuse is removed and, if some is left, replaced by one with the rest, from the same giver: both stay in history. Whoever gave it is told (`hours_excuse_reduced`), and the feed records `hours_excuse_reduced` (seen with `salary:view`). A whole-month excuse never changes: its giver is told (`wholeMonth: true`) and decides. `GET /api/me/day` carries `excuse: { day, monthMinutes, wholeMonth }` (null when none) so the log window warns first. Hours on a day of approved time off wait for approval, and never take that day off the time off.
- **`moves`** saves the timeline's swap: other entries of the caller moved to make room, `[{ id, startedAt, endedAt }]` (at most 20). They are checked with the new entry and saved in the same transaction, or not at all.
- The timer runs in the client; stopping it logs an entry through `POST /api/work-entries`.
- **An entry can carry one photo, video or document** (PDF, Word, Excel, PowerPoint or CSV, from `POST /api/files/document`; 24 Nov 2026) (`attachmentFileId`, one of the author's own uploads, attached once), returned as `attachment`. Whoever may read the entry can download it ([files.md](files.md)).
- Logging never adds the person to the project's members.

**Events:** `work_entry_logged`, `work_entry_updated` (also once per moved entry), `work_entry_deleted`, `work_entry_restored`, with the entry as the subject and its minutes in the payload.

**Notifications** go to the active people who see everyone's work in Design (`work_entry:view_all`), never the author, following `notifyEntry`:

| `notifyEntry` | Sends |
|---|---|
| `all` | One `work_logged` notification per entry (author, project, minutes and description in the payload) |
| `long` | The same, only for entries of 3 hours or more |
| `digest` | One `work_digest` notification per recipient per company day (digest key `work-digest-YYYY-MM-DD`). Each entry adds 1 to `count`, adds its minutes to the payload's `minutes`, and marks it unread again |
| `off` | Nothing |

**Reading:** `from` and `to` are company-time-zone days, both inclusive, matched on the start time. `search` matches the description or project title (every word). Each entry carries the person, the project, `minutes`, `overtimeMinutes`, `commentCount` and `canEdit`.

**Overtime:** an entry's `overtimeMinutes` is its part of the person's overtime that day; the rest of its minutes are normal time. It comes from the rule pay uses (`Business/Payroll/Overtime.cs`, see [company.md](company.md)), through `IOvertimeService`, which loads the person's whole day: time within hours beyond what the day requires counts against the day's latest work, so an entry's overtime depends on the rest of that person's day, on every project.

**Outside the original scope** (`outsideScope` on an entry): work the client asked for beyond what was agreed with them, a change or something new. The system can't tell; whoever logs the work ticks it.
- `POST` and `PUT /api/work-entries` take `outsideScope`. Left out, a new entry is within the scope and an edited one keeps what it had, so a save that doesn't know the flag never clears it.
- Admins who see everyone's work (`work_entry:view_all`) correct it on anyone's entry with `PUT /api/work-entries/{id}/scope`, after the edit window too, but never in a closed month (`422 month_closed`). It is recorded as an update in the activity feed.
- `GET /api/projects/{id}/work` splits the hours: `outsideScopeMinutes` for the whole project and for each contributor. The CSV export has an Outside scope column.

**CSV export** (`work-entries-<from>-to-<to>.csv`): UTF-8 with a byte-order mark and CRLF line ends, oldest first, one row per entry. Columns: Date, Weekday, Start, End (company time zone, in the company's 12- or 24-hour format), Hours (2 decimals), Overtime hours (2 decimals, as above), Employee, Email, Team, Project, Code (the project's full code), Client (`Internal` for internal projects), Task, Outside scope (`Yes` or `No`), then **Hourly rate, Currency, Labour cost** only for callers with `financial:view`, then Entry id. The rate is the person's hourly cost in force on the day worked, in its own currency (`ProjectFinance.RateOn`, the same rule as project cost); the cost is hours × rate, rounded to cents. A cell that would start with `=`, `+`, `-`, `@`, a tab or a carriage return (a typed description, say) gets a leading `'`, so a spreadsheet shows it as text instead of running it as a formula; numbers are left alone. Exports use the `export` rate-limit policy: 10 a minute per user (`RateLimiting:ExportPermitsPerMinute`).

## My work and a person's summary

| Method and path | Needs | Purpose |
|---|---|---|
| `GET /api/me/work-summary?from=&to=&projectId=&search=` | `work_entry:view_own` | The caller's totals and series (below) |
| `GET /api/employees/{userId}/work-summary?from=&to=&projectId=&search=` | `work_entry:view_all` | The same for someone else (their profile). A person of a domain the caller can't see reads as `404` |
| `GET /api/employees/{userId}/overtime?month=YYYY-MM` | `work_entry:view_all` | Their overtime in a month (this month by default), day by day: the profile's overtime panel (below) |
| `GET /api/employees/{userId}/hours?page=1` | `salary:view` | Their hours ledger, 12 months a page: the profile's hours balance (below) |
| `GET /api/employees/{userId}/labour-cost` | `financial:view` | Their profile's "cost to the company": the labour cost of their work this quarter so far and all time, and the 8 projects it cost most on (all time, those with only unconverted cost included), priced like project cost (paid breaks included). Work is logged on Design projects only, so a caller who can't see Design (someone moved to Execution, seen by an Execution admin) gets no work and no projects |
| `GET /api/me/projects` | `work_entry:view_own` | Every active and on-hold Design project, with the caller's own time on it |
| `GET /api/me/projects/{id}/work` | `work_entry:view_own` | The caller's work on one project and the team's latest entries there |
| `GET /api/me/day?date=` | `work_entry:view_own` | One day (today by default): the caller's entries and the domain's meetings, earliest first, for the day timeline |

Everything is calculated from the entries on each request (`Business/WorkEntries/WorkStats.cs`); nothing is stored. An entry counts on the company-time-zone day it starts on, and weeks start on the company's week start (`company_settings.week_start`, Monday until the company settings exist).

- **Summary:** today, each day of this week, this week, the whole of last week, this month, this quarter, and last quarter up to the same number of days (for a fair comparison); all-time minutes (with `totalOvertimeMinutes`), entries, first day and projects; active days and the longest run of consecutive active days in the last 365 days; the last 16 weeks; every active day of the last 365 days (for the heat map); and time per project (with each project's `overtimeMinutes`). Each day of this week and each active day carries `tint`, the colour of the project with the most of the person's time that day (a tie goes to the lower project id; null on a day without work), so the day is drawn in it ([projects.md](projects.md#colours)). `from`, `to`, `projectId` and `search` narrow only the time per project.
- **Made-up and real overtime** (`overtime` in the summary, decided 23 December 2026): all time and this month, `loggedMinutes` (everything outside the schedule), `madeUpMinutes` (the part that made up missing hours, each month as its hours ledger has it) and `realMinutes` (the rest; not what is paid, which also depends on the monthly threshold). It is null for whoever keeps no hours balance, and on someone else's summary for a caller without `salary:view`, who gets `totalOvertimeMinutes` alone.
- **My projects:** every open project, as the prototype shows them to employees (not only those they are members of): whether it accepts work, the caller's minutes and latest start, the people who logged on it (most time first, names only), and the latest activity. Other people's hours stay private. Projects the caller worked on come first, most recent first, then the newest.
- **My project work:** the caller's minutes (with `myOvertimeMinutes`), entries and minutes this week on the project; how many people logged there and the project's total minutes; the caller's 12 latest entries; the caller's last 8 weeks there; and the 6 latest entries by other people (name, start and description, as the prototype's "Team activity").
- **My day:** the day's logged minutes with `overtimeMinutes`, and each entry with its own.
- **A person's overtime and hours** have the same shape as the caller's own (`GET /api/me/overtime` and `GET /api/me/hours`, see [me.md](me.md)), built the same way. A person of a domain the caller can't see reads as `404`, and people who have left stay readable. On their overtime, what made up missing hours (`madeUpMinutes`, `paidMinutes`, and each entry's `madeUpMinutes`) is pay information: it is null unless the caller holds `salary:view`, as in the prototype where only super admins see it. The hours ledger needs `salary:view` altogether. For someone who has left, it runs up to the month they left.
- **Overtime** figures are the overtime part of the minutes next to them (see "Overtime" above); the rest is normal time. The prototype shows them as normal and overtime columns.

## Everyone's work by project and person

| Method and path | Needs | Purpose |
|---|---|---|
| `GET /api/projects/{id}/work?from=&to=&search=` | `work_entry:view_all` | A Design project's work (the admin project page) |
| `GET /api/projects/{id}/work/people/{userId}?from=&to=&search=` | `work_entry:view_all` | One person's work on the project (the contributor drawer). `404` if they have none |
| `GET /api/projects/{id}/timeline` | `work_entry:view_all` | The project's history day by day (the admin Timeline tab) |
| `GET /api/projects/{id}/timeline/entries?from=&to=` | `work_entry:view_all` | The entries that start in a range of company days (both included, at most 366), in time order, each with the person and their team: the Timeline tab's lanes, its "who was working" snapshot and its one-day view grouped by team |
| `GET /api/work/people?search=&teamId=` | `work_entry:view_all` | Everyone of the Design domain who isn't deactivated, with their hours (the Employees page), most this week first. Each row has `online` and `lastSeenAt` ([messaging.md](messaging.md#online-and-last-seen)), `minutesLast30Days` (the page adds them up per team), `overtimeMinutesThisMonth`, and, with `financial:view`, today's `hourlyRate` and all-time `labourCost`. The all-time minutes, entries and latest start are counted by the database; the entries themselves are read back only as far as the row's windows go, or over all time for `financial:view` (the cost is priced entry by entry) |

- **Project work:** total minutes (with `totalOvertimeMinutes`), entries, people and latest start; the activity level from the last 14 days (busy from 45 h a week, steady from 15 h, quiet with any work, otherwise none) with the last 14 and previous 14 days' minutes; weekly minutes from the project's start (4 to 30 weeks, ending today or on completion); minutes per weekday and hour of the day, each entry spread over the hours it covers; and the contributors within `from`/`to` whose work matches `search` (entries, minutes with `overtimeMinutes`, share of what matched, latest start, last 8 weeks). `search` is the prototype's "filter work text": every word must be in the description. It narrows only the contributors.
- **Contributor:** within the same `from`, `to` and `search`: minutes with `overtimeMinutes`, entries, share of all the project's minutes, last 10 weeks, and the 40 latest entries.
- **Timeline:** every company day with work or a meeting, from the project's start to today (or its completion). Work that runs past midnight counts on each day it covers. Each day has its minutes, the people who worked (most first) and the meetings. It also lists the project's status changes and progress (`project_created`, `project_hold`, `project_resumed`, `project_completed`, `project_archived`, `project_reopened`, `progress_set` with the new progress), oldest first, and the quiet gaps: runs of 4 days or more without work. The client draws the timeline from these.
- **People:** each person's minutes this week, this quarter and in total, entries, latest start, focus (the project with the most time in the last 14 days) and last 8 weeks. `search` matches name, email or position.
- **Labour cost** (contributors and people) is only returned to callers with `financial:view`. It comes from the shared finance calculator (`ProjectFinance.PriceLabour` and `ToUsd`): each hour at the person's hourly cost in force that day, in USD at that day's exchange rate, with any unconverted amount in its own currency and the minutes of people with no pay record counted apart. It therefore always agrees with the project's cost.

## Comments

| Method and path | Needs | Purpose |
|---|---|---|
| `GET /api/work-entries/{id}/comments` | Whoever can read the entry | Oldest first, with the author's name and role |
| `POST /api/work-entries/{id}/comments` | `work_entry:comment` | `{ body, sendToGroup }`. Returns `201` |

- A comment is 1 to 2000 characters. Comments can't be edited or deleted.
- `sendToGroup` also posts the comment to the entry author's team chat, as a card mentioning everyone in it (see [messaging.md](messaging.md)). An author in no team gives `422 no_team_chat`.
- The entry's author gets an `entry_comment` notification (commenter's name, the text and the entry's description), unless they wrote it themselves.
- Event: `work_entry_commented`, with the entry as the subject and the comment id in the payload.

## Meetings

| Method and path | Needs | Purpose |
|---|---|---|
| `GET /api/meetings?domain=&projectId=&mine=&from=&to=` | `project:view` | Meetings of every project the caller can see, and the general meetings they may see, earliest first. `domain` keeps that domain's (company-wide general meetings stay in); `mine=true` keeps those the caller set; `from`/`to` are company days a meeting overlaps |
| `GET /api/projects/{id}/meetings` | `project:view` | A project's meetings, earliest first |
| `GET /api/projects/{id}/meetings/invitees` | `meeting:create` or `meeting:manage` | Who may be invited to the project's meetings: everyone who sees the project but the caller, by name (`id`, `name`, `photoFileId`, `team`). For the form's invite picker |
| `POST /api/projects/{id}/meetings` | `meeting:create` or `meeting:manage` | `{ startsAt, endsAt, topic, description, attendeeIds }` (`attendeeIds` optional: the invitees). Returns `201` |
| `POST /api/meetings` | `meeting:manage` | A general meeting: `{ startsAt, endsAt, topic, description, domain, attendeeIds }`. Returns `201` |
| `PUT /api/meetings/{id}` | `meeting:manage`, or `meeting:create` for your own | Moves, resizes or renames a meeting (the same body); `attendeeIds` replaces a general meeting's people or a project meeting's invitees (left out, they stay) |
| `DELETE /api/meetings/{id}` | `meeting:manage`, or `meeting:create` for your own | Soft delete (`deleted_at`). Returns `204` |
| `PUT /api/meetings/{id}/notes` | `project:view`; whoever set it, its invitees or attendees, or `meeting:manage` | `{ notes }`: what the meeting agreed, up to 4000 characters, saved trimmed; blank clears them. Returns the meeting |

Rules (`Business/Meetings/MeetingRules.cs`):

- Project meetings belong to projects of either domain. New ones are set on active projects only (`422 project_not_active` on hold, `422 project_closed` once finished, 28 Oct 2026); those already set can still be moved or removed while the project is on hold. Execution sites have them too (decision D10, reversed on 29 Sep 2026).
- Times are UTC instants in whole minutes. A meeting lasts at least 5 minutes and starts and ends on the same company-time-zone day (`400`). Past days are allowed.
- Topic up to 200 characters, description up to 2000; both optional.
- A project meeting is a project-wide block: everyone who sees the project sees it. A meeting is not work time and never counts in hours.
- **Invitees** (17 Nov 2026): a project meeting may also invite people, in `attendeeIds` (`attendees` in the response; none by default). Each one must be an active person who sees the project, that is, holds `project:view` and sees its domain, super admins included (`400` otherwise); up to 100. They are who gets told: `meeting_invited` when it is set or they are added later, `meeting_moved` when its time changes, `meeting_cancelled` when it is deleted or they are taken out. A meeting manager it invites gets the invitation instead of `meeting_scheduled`. Time off is checked as for general meetings (below).
- **Reminder** (17 Nov 2026): a project meeting's invitees and a general meeting's attendees get `meeting_soon` in the 10 minutes before it starts, once per start time ([notifications.md](notifications.md#scheduled-notifications)).
- Events: `meeting_created`, `meeting_updated`, `meeting_deleted`, with the meeting as the subject and its topic and times in the payload. General meetings write none, as the domain's feed is read by people who aren't in them.

**General meetings** (28 Oct 2026) are about no project. `meeting:manage` (admins and super admins) sets them, from the Overview pages' Meetings tab:

- **Where it belongs** (`domain`): the domain asked for, which the caller must see (`404` otherwise); left out, the whole company for someone with `company:view`, otherwise the caller's own business. The response's `domain` is null for a company-wide meeting; `project` is null.
- **Attendees** (`attendeeIds`, `attendees` in the response): at least one besides whoever sets it, each an active person the setter can see who belongs where the meeting does (super admins belong everywhere), up to 100 (`400` otherwise).
- **Who sees it** (`MeetingRules.CanSeeGeneral`): its attendees and whoever set it, and holders of `meeting:manage` who see its domain; a company-wide one, those with `company:view` instead. Anyone else gets `404`. Attendees see it among their meetings and on their day (`/api/me/day`).
- **Who changes it:** whoever set it, or holders of `meeting:manage` who see it. Attendees can't (`403`).
- **Time off:** nobody is put in a meeting on a company day they are off (`422 meeting_attendee_off`), neither when it is created, when attendees are added, nor when a meeting they attend is moved onto such a day. Meetings they were already in stay ([time-off.md](time-off.md)).
- **Notifications** to attendees, from whoever acted: `meeting_invited` when added (on creation or an edit), `meeting_moved` when its time changes (to those who stay), `meeting_cancelled` when it is deleted or they are taken out.
- Tables: `project_meetings.project_id` is null and `domain_code` set (or null company-wide) for a general meeting; `meeting_attendees` holds its people, and a project meeting's invitees.

**Notes** (15 Dec 2026): a meeting keeps what was agreed (`notes`, with `notesUpdatedAt` and `notesUpdatedBy`; `canWriteNotes` says whether the caller may write them). Whoever set it, the people in it (a project meeting's invitees, a general meeting's attendees) and holders of `meeting:manage` who see it write them (`403` for anyone else who sees it); everyone who sees the meeting reads them. A project meeting's notes change while its project is open (`422 project_closed` otherwise). Each save replaces them and keeps who wrote them last. Proton writes them on a card (`propose_meeting_notes`) and reads them with the meeting.

**Who sets meetings:** everyone holds `meeting:create` by default, in both domains, so employees set meetings and move or remove the ones they set (someone else's is `403`). `meeting:manage` (admins and super admins) covers every meeting. When someone without `meeting:manage` sets a meeting, the active people of the domain who hold it (not the setter) get a `meeting_scheduled` notification with the setter's name, the project, topic and times, as in the prototype.

## BOA

The BOA (1 Dec 2026) is the record a Design project keeps for its client, the sheet the CEO used to keep in Excel: day
by day, what the client asked for or sent (**receipts**), what the studio issued (**submissions**), what a meeting
decided (**minutes of meetings**) and the client's own **comments**. It is shown on the project's BOA tab and downloaded
for the client as a PDF or an Excel workbook, at any point of the project, mainly to explain variation orders.

| Method and path | Needs | Purpose |
|---|---|---|
| `GET /api/projects/{id}/boa` | `boa:manage` | The rows, oldest day first (`entries`), and how many hold receipts, submissions, minutes and are outside the scope |
| `POST /api/projects/{id}/boa` | `boa:manage` | `{ date, receipts, submissions, minutes, clientComments, outsideScope }`. Returns `201` and the row |
| `PUT /api/projects/{id}/boa/{entryId}` | `boa:manage` | Replaces the row, its day included |
| `DELETE /api/projects/{id}/boa/{entryId}` | `boa:manage` | Removes it for good. Returns `204` |
| `GET /api/projects/{id}/boa/pdf?from=&to=` | `boa:manage` | The client's copy (`boa-<code>-<today>.pdf`): the letterhead, the project, client and days covered, a line of counts, then the rows month by month, those outside the scope marked. A4 on its side, with the company's mark behind each page like every document a client receives |
| `GET /api/projects/{id}/boa/xlsx?from=&to=` | `boa:manage` | The same rows as an Excel workbook (`.xlsx`): a title block, then Date, Receipts, Submissions, Minutes of meetings, Client comments and Outside scope under a frozen, filterable header. Texts are written as text, never as formulas |

- **Who:** `boa:manage`, a Design permission super admins hold; it can be granted to anyone who sees Design. It covers
  reading too: nobody else sees the tab. Projects of a business the caller can't see read as `404`, and an Execution
  site is refused (`422 not_for_this_domain`).
- **Rows:** a company day (any day this century, past or future: the keeper dates each row as they choose and can move
  it) and up to 4,000 characters in each text, with line breaks kept; at least one text is needed (`400`). Text is
  trimmed and an empty one is kept as nothing. **Outside scope** marks a row whose work goes beyond what was agreed with
  the client: the work a variation order covers.
- Saving a row replaces all of it. Each row keeps who added it and who last changed it, and when. No activity events or
  notifications: the BOA is the keeper's own record.
- **Downloads:** `from` and `to` (both optional, both included) narrow the days; left out, the PDF says the days of its
  first and last rows. They use the `export` rate limit (10 a minute per person).
- Proton opens the tab for these changes and makes none itself (`ProtonCoverage`).
- Table `boa_entries` (migration `Boa`): `project_id`, `date`, the four texts (up to 4,000 characters), `outside_scope`,
  `created_at`/`created_by_id`, `updated_at`/`updated_by_id`. Deleting a flake project deletes its rows.

## Reports and dashboard

| Method and path | Needs | Purpose |
|---|---|---|
| `GET /api/reports/work?from=&to=&projectId=&userId=&clientId=&internal=` | `report:view` | The Reports page for a range of company days (default: this quarter so far; at most three years). `clientId` keeps one client's projects, `internal=true` the projects with no client. `quarterly` (the last 6 quarters by company day) is added up by the database |
| `GET /api/reports/overview?period=quarter\|month\|last30\|custom` | `report:view` | The Design dashboard for a period and the one before it. `custom` takes `from` and `to` (at most three years; `to` after today counts to today) and compares with as many days just before |
| `GET /api/reports/utilization?month=` | `report:view` | How much of their expected hours each Design employee and department logged in a month, with excused hours, overtime and each person's project mix. Hours only (see "Utilization" below). `month` is any day of the month, this month when left out; a future month is `400 validation_failed` |
| `GET /api/reports/not-logging` | `report:view` | The Design employees who have logged no work this week, with their hours so far (see "The Not logging page" below) |
| `GET /api/reports/workload/{domain}?teamId=&userId=` | `report:view` | Who of the business (`design` or `execution`) is overloaded and who has room, each from stated rules with its facts. Hours and what is due only, never pay (see "Workload" below) |
| `POST /api/reports/not-logging/{userId}/reminder` | `report:view` | Asks one of them to log their hours: a `hours_reminder` notification. `404` if they are not a Design person; `409 logged_this_week` if they have logged work this week; `409 already_reminded` if anyone reminded them today |
| `POST /api/reports/not-logging/reminders` | `report:view` | Reminds everyone on the list who was not reminded today. Returns `{ reminded, skipped }`; nobody to remind is `{ reminded: 0, skipped }`, not an error |

Callers who can't see Design (an Execution admin holds `report:view` too) get `404`. Money is only included for callers with `financial:view`, and comes from the shared finance calculator. Utilization never has money.

- **Work report:** total minutes (with `overtimeMinutes`), entries, projects, people, the average entry and the busiest week; weekly minutes (3 to 20 weeks ending with the range); minutes by project (status, entries, people, share, weekly), by client (`null` for internal work) and by person (with each person's `overtimeMinutes`); people against the six busiest projects (each row with its `overtimeMinutes`, on every project); Design projects completed in the range (their dates, days taken, and all their minutes and people, whatever the filters); the last 6 quarters of all Design work (whatever the range and filters).
- **Money** (`financial:view`): labour cost of the range's work; expenses of every Design project dated in the range, in USD (whatever the project and person filters, as in the prototype); their total; the all-time profit of every client project; revenue, cost and profit of each project worked on in the range; and labour cost by person. The prototype's monthly "revenue against cost" chart needs past progress, which isn't kept, so it isn't returned.
- **Overview:** the period so far against the one before (quarter to date against the same number of days of last quarter, month to date against the whole last month, the last 30 days against the 30 before): minutes (with the period's `overtimeMinutes`), entries, the average entry, weekly minutes of both, how many active people logged this week, minutes by project (top 8), projects by status, and the busiest project this week.
- **Needs attention** (at most 5, in this order): active projects with no work for 7 days or more (only while `notifyIdle` is on), active projects at 90% or more, projects on hold (with the days since they were put on hold), and how many employees haven't logged this week, with the first 3 of them by name (`people`).
- **Overtime** is the overtime part of the minutes it stands next to (see "Overtime" above). With a project or person filter, the matching entries are still judged against each person's whole day.

**Utilization** (`GET /api/reports/utilization`, `Services/Reports/Implementation/UtilizationService.cs`, rules in `Business/Reports/UtilizationRules.cs`): logged against expected hours, from the same hours ledger Salaries and a person's hours page use (`SalaryCalculator.LedgerOf`, [company.md](company.md), "The hours ledger"). Hours only, in minutes.

- **Who is listed:** Design employees with a ledger in the month (`PayrollInputs.LedgerApplies`), employed in it. Admins, super admins and site staff are on fixed salaries and log no hours, so they aren't listed; neither is someone in a month paid as a fixed salary because they were an admin on any day of it.
- **Each figure** (`UtilizationRules`):
  - `loggedMinutes`: every minute logged in the month (to today while it runs);
  - `expectedMinutes`: the required hours of the month's working days on the person's calendar, from joining and up to leaving, so far while the month runs;
  - `excusedMinutes`: excused minutes and days, paid or not, and time off, within the expected hours;
  - `availableMinutes` = expected − excused, never below 0: what there was to log;
  - `overtimeMinutes`: the time past each day's required hours, as employees see it on their own overtime page;
  - `utilization` = logged ÷ available, a fraction to 4 decimals (0.92 is 92%; past 1 with overtime); `null` with nothing available.
- **The response:** `month` (its first day), `inProgress` (this month, which runs to today), `total`, `departments[]` and `people[]`, then `basis` (`method`, `assumptions`, `leftOut`).
  - `total` and each department's `hours` are the sums of their people's minutes, with the utilization of that sum (not an average of percentages).
  - `departments[]`: `teamId` (`null` for people in no department, named "No department", listed last), `name`, `people` (how many) and `hours`, by name. A department is the person's department today.
  - `people[]`, by name: `userId`, `name`, `department`, `hours`, and `projects[]`, the project mix: each project's `projectId`, `title`, `minutes` and `share` of the person's logged minutes (a fraction), the most first.
- **Never pay.** The shortfall, which overtime made up missing hours (`madeUpMinutes`), the overtime paid, the hours balance and any money are pay information and stay out ([company.md](company.md)).
- **Who sees per-person hours (owner decision, 11 Nov 2026):** holders of `report:view` (admins and super admins by default) see each Design employee's logged, expected and excused hours, overtime and project mix here, with no pay figure. Until then a person's expected hours were `salary:view` only. These stay `salary:view` only: the hours ledger (`GET /api/employees/{userId}/hours`: the balance, shortfall and made-up hours), `madeUpMinutes` and `paidMinutes` on a person's overtime, Salaries and Project pay.

### Workload

Who is overloaded and who has room (roadmap item 5, owner decisions 15 Dec 2026), on the Workload page and for Proton
(`analyze_team_workload`). `GET /api/reports/workload/{domain}` (`Services/Reports/Implementation/WorkloadService.cs`,
pure rules in `Business/Reports/WorkloadRules.cs`) needs `report:view` and the business: `design` or `execution`, one
the caller sees, else `404` (any other domain too). `teamId` keeps one department, `userId` one person (someone it
doesn't read gives no one); each is checked to be above 0 (`400`).

- **Who is read:** active employees of the business. Admins and super admins are on fixed salaries and log no hours, so
  they aren't read.
- **What is read, Design** (each employee): their hours over the 4 weeks to yesterday, from the hours ledger's
  calculators (`NotLoggingRules.HoursOf`, as the Not logging page): `loggedMinutes`, `availableMinutes` (expected less
  excused days and time off), `overtimeMinutes` and `pace` = logged ÷ available (to 4 decimals, `null` under 40 hours
  to log); the open projects (active or on hold) they logged on in the last 14 days, most minutes first, each with its
  target date and whether it is due (target date within the next 14 days, or past); their open requirements overdue and
  due in the next 14 days, and the next deadline still ahead; the meetings they are in over the next 7 days; and their
  granted time off in the next 14 days, with how many of its days are their working days.
- **What is read, Execution** (each site staff member): the sites they oversee (`project_staff`), active ones first; on
  hold ones are listed and never counted. No hours (site staff log none), so no pace, overtime or time off.
- **Signs** (each with its `fact` and `rule`, in words, and `hard` when it makes someone overloaded on its own):
  - `overtime` (Design, hard): `LoadOvertimeHours` (12) or more hours of overtime in the 4 weeks;
  - `many_sites` (Execution, hard): `LoadManySites` (4) or more active sites; else `sites`: `LoadSites` (3) or more;
  - `overdue`: any requirement assigned to them past its deadline;
  - `due_soon`: `LoadDueRequirements` (3) or more requirements due in the next 2 weeks, or `LoadDueProjects` (2) or
    more of their projects or sites due in the next 2 weeks or overdue;
  - `spread` (Design): `LoadSpreadProjects` (4) or more open projects worked on in the last 2 weeks.
- **Room** (only with no sign, and never for someone away): `under_hours` (Design: under `LoadRoomPacePct`, 80%, of
  the hours there were to log logged, which may mean room or hours not logged) and `few_commitments` (at most one open
  project worked on, or one active site, and nothing due).
- **Caveats:** `away` (off `LoadAwayWorkingDays`, 3, or more working days in the next 2 weeks: never said to have
  room) and `limited_history` (under 40 hours to log in the 4 weeks: the pace says nothing).
- **Levels:** `overloaded` (a hard sign, or two signs or more), `busy` (one sign), `has_room` (no sign, room shown),
  `steady` (the rest). People come most loaded first; `roomRank` (1 = most room) orders them by level, then fewer
  signs, not away, the lowest pace (none last), the fewest things due, the fewest projects or sites, and name. `counts`
  has each level's number, and `basis` the rules and what is left out.
- **The thresholds** are the owner's, in configuration (`Proton:Insights`, `ProtonInsightOptions`, the `Load*` keys,
  with the defaults above), like Financial Intelligence's.
- **Left out:** pay (never part of it), excused minutes that aren't whole days (they stay in the hours there were to
  log), and meetings as a sign (they are shown, never counted). It says how much is on someone's plate, never how well
  they work. Employees can't see it, their own row included: they never see colleagues' hours.

### The Not logging page

The dashboard's "not logging" attention item has a page behind it (`Services/Reports/Implementation/NotLoggingService.cs`, rules in `Business/Reports/NotLoggingRules.cs`). It needs `report:view` and Design, like the dashboard: anyone else gets `404` (or `403` without `report:view`).

- **Who is listed:** active Design people whose role is employee and who have logged no work since the start of this week (the company calendar's first day of the week, to today). `NotLoggingRules.Of` is the one place that chooses them, used by the dashboard's count too, so the count and the page never differ. By name.
- **`GET /api/reports/not-logging`** returns `weekStart`, `today` and `people[]`: `id`, `name`, `email`, `photoFileId`, `loggedMinutes`, `expectedMinutes`, `overtimeMinutes` and `remindedToday`.
  - The three minutes figures are colleagues' hours: they are `null` unless the caller also holds `work_entry:view_all`.
  - They come from the hours ledger's calculators, for the days from `weekStart` to today (a week can span two months): `overtimeMinutes` is the overtime of the work logged those days; `loggedMinutes` is that work plus the break taken on days where the break counts; `expectedMinutes` is what the ledger expects of the working days they were employed (`HoursLedger.WorkingDaysIn`), less excused days and time off. From 1 December 2026 the break counts, so a 9 to 5 expects 8 hours a day and a full 9 to 5 is not overtime; before, it expects 7. A month that has no ledger for the person (paid as a fixed salary) counts nothing.
- **Reminders:** `POST /api/reports/not-logging/{userId}/reminder` and `POST /api/reports/not-logging/reminders` send a `hours_reminder` notification ([notifications.md](notifications.md)): "{sender} wants you to log your hours for this week now." Both return `{ reminded, skipped }`.
  - One person: `404` if they are not an active Design employee; `409 logged_this_week` ("{name} has already logged work this week.") if they are not on today's list; `409 already_reminded` ("{name} has already been reminded today.") if anyone reminded them today.
  - Everyone: reminds each person on the list not yet reminded today; `skipped` counts those who were. Nobody to remind is `{ reminded: 0, skipped }`.
- **Proton** (15 Dec 2026) reads the list with `get_not_logging` (without the email, and with the last day of any time off each person is on this week) and reminds one person or everyone through `propose_logging_reminder` (Messaging, strong): the card names who will be reminded and who already was today, and nothing is sent before Confirm ([proton.md](proton.md)).
- **Once a day, from anyone:** each reminder is sent with the key `hours-reminder-{company day}` (`INotificationSender.SendOnceAsync`), which stores a `NotificationSentKey` per person. Those keys are not deleted with the old notifications (only notifications are, after a week), and `remindedToday` and the `409` read them. If two admins remind the same person at the same moment, the key's primary key refuses the second: `409 already_reminded`.

## Activity feed

| Method and path | Needs | Purpose |
|---|---|---|
| `GET /api/activity?group=&domain=&projectId=&clientId=&internal=&userId=&from=&to=&page=1&pageSize=40` | `activity:view` | Events of the domains the caller can see, newest first. `from` and `to` (company days, both inclusive, `to` not before `from`) keep the events of those days. `domain` (`design` or `execution`) keeps that domain's events only, without company-level ones; a domain the caller can't see gives an empty page. `internal=true` keeps the events of projects with no client (not with `clientId`) |
| `GET /api/activity/today` | `activity:view` and `work_entry:view_all` | Design work that started today: minutes, entries, people, and minutes by the hour they were logged |

- **Groups** (the filter chips, `Business/Activity/ActivityGroups.cs`): `work` (work entries and their comments), `money` (revenue, expenses, fee, supervision, finalising, and Execution's site expenses, labour weeks and labour defaults; older rows also hold markups and material prices), `billing` (billing settings, exchange rates, invoices, payments, client BOQs and variation orders), `projects` (projects, progress, requirements, meetings, clients), `people` (people, pay changes, permissions, teams) and `company` (company-level events with no domain).
- **Who sees what:** work events only with `work_entry:view_all`; `amount` and `prevAmount` only with `financial:view` (payloads never hold money; the rates in `supervision_rate_set`'s payload, and the markup in an older `material_markup_set`'s, also need `financial:view`); company-level events (overhead, working time, schedules, company settings, exchange rates) only with `company:view`. The other domain's events never appear.
- Each item has the actor, project and client by name, the subject, the payload as recorded, and for work events the entry as it is now (`null` once deleted). `clientId` matches the event's client or its project's client; `userId` matches who did it.
