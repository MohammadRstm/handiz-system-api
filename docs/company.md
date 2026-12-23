# Company layer

Settings, working time, personal schedules and company overhead. These belong to neither domain. Every permission here is a company permission, held by super admins by default and grantable to others (see [authorization.md](authorization.md)). Everything in the prototype's company area is covered.

## Endpoints

| Method and path | Needs | Purpose |
|---|---|---|
| `GET /api/company/settings` | Signed in | Name, address and website (for the letterhead of invoices and BOQs), time zone, week start, time format, default currency |
| `PUT /api/company/settings` | `company_settings:manage` | Saves them; the first save creates the settings row. Address (up to 300 characters) and website (a web address such as `indetails.com`) are optional; leaving one out clears it |
| `PUT /api/company/logo`, `DELETE …` | `company_settings:manage` | `{ fileId }`: the company logo, from the caller's upload, whether or not the rest of the settings were saved ([files.md](files.md)) |
| `PUT /api/company/contact-email` | `company_settings:manage` or `website:manage` | `{ email }`: the company's own address, which the website shows and its contact form sends to ([website.md](website.md)). Empty clears it; it comes back as `contactEmail` on the settings |
| `PUT /api/company/voice-transcripts` | `company_settings:manage` | `{ enabled }`: whether daily logs' voice notes are written out in words, which sends each recording to OpenAI, the transcription provider. Off until someone turns it on; `voiceTranscripts` on the settings ([execution.md](execution.md#site-staff-and-daily-logs)) |
| `PUT /api/company/proton-files` | `company_settings:manage` | `{ enabled }`: whether Proton may read project files, which sends their content to Anthropic, its model provider. It is off until someone turns it on, and comes back as `protonReadsFiles` on the settings ([proton.md](proton.md)) |
| `PUT /api/company/branding` | `company_settings:manage` | `{ theme, orbStyle }`: the app's colours (`default`, `monochrome`) and Proton's orb (`colour`, `greyscale`) ([Branding](#branding)) |
| `PUT /api/company/sign-in-picture`, `DELETE …`; `PUT /api/company/background-mark`, `DELETE …` | `company_settings:manage` | `{ fileId }`: the picture beside the sign-in form, and the mark shown faintly behind the home page, from the caller's upload |
| `GET /api/company/branding`, `GET /api/company/logo` | Anyone | The name and whether there is a logo, and the logo's image, for the sign-in page; branding also carries the developer's WhatsApp number (`supportWhatsApp`, [me.md](me.md#contact-the-developer)) and the look (`look`: `theme`, `orbStyle`, `signInPictureFileId`, `backgroundMarkFileId`) |
| `GET /api/company/sign-in-picture`, `GET /api/company/background-mark` | Anyone | The two pictures' images, or `404` |
| `GET /api/company/working-time` | Signed in | The policy in force today and every dated policy, newest first |
| `POST /api/company/working-time` | `working_time:manage` | A new working week, break, overtime multiplier and overtime threshold from a date |
| `GET /api/company/schedules?domain=&search=` | `schedule:manage` | Everyone's week (their own or the company's) and the hours it requires |
| `GET /api/company/schedules/pdf?domain=&search=` | `schedule:manage` | The same list as a landscape PDF to print or keep (10 a minute per user); see [documents.md](documents.md) |
| `GET /api/company/schedules/export?domain=&search=` | `schedule:manage` | The same list as CSV, a row per person (10 a minute per user) |
| `GET /api/holidays?year=` | Signed in | The company holidays with a day in the year (this year by default), first day first: `[{ id, name, days }]` |
| `GET /api/holidays/hours?days=` | `working_time:manage` | How many Design employees already logged hours on those days (`{ people }`), for the holiday form: a holiday turns those hours into overtime |
| `POST /api/holidays`, `PUT …/{id}`, `DELETE …/{id}` | `working_time:manage` | `{ name, days, starts? }`: adds, changes or removes a company holiday (`201`, `200`, `204`); `starts: [{ day, minute }]` names the days that start at an hour ([below](#company-holidays)) |
| `PUT /api/employees/{id}/schedule` | `schedule:manage` | A person's own week, or back to the company week, from a date |
| `GET /api/company/overhead` | `company:view` or `overhead:manage` | Every overhead line with its category, this month's totals per currency and per category |
| `GET /api/company/overhead/monthly?months=13` | `company:view` or `overhead:manage` | Overhead per month, per currency (1–36 months, ending this month), with the month's one-off expenses (`oneOffTotals`) |
| `POST /api/company/overhead` | `overhead:manage` | Adds a line |
| `GET /api/company/overhead/one-offs?month=YYYY-MM` | `company:view` or `overhead:manage` | A month's one-off expenses (this month by default, never a future one), newest day first, with a total per currency and whether the month is still open |
| `POST /api/company/overhead/one-offs`, `PUT …/{id}`, `DELETE …/{id}` | `overhead:manage` | Adds, changes or removes a one-off expense (`201`, `200`, `204`); only while its month is the current one |
| `PUT /api/company/overhead/{id}` | `overhead:manage` | Renames it or changes its category |
| `GET /api/company/overhead/groups` | `company:view` or `overhead:manage` | The categories, first to last ("Other" last), with how many lines and one-offs use each |
| `POST /api/company/overhead/groups`, `PUT …/{id}`, `DELETE …/{id}` | `overhead_category:manage` | Adds (before "Other"), renames or removes (unused only) a category |
| `POST /api/company/overhead/{id}/amounts` | `overhead:manage` | A new monthly amount from a month |
| `POST /api/company/overhead/{id}/currency` | `overhead:manage` | `{ currency, amount, fromMonth }`: charges it in another currency from a month (this month when empty). Returns the line charged from then |
| `POST /api/company/overhead/{id}/cancel`, `/resume` | `overhead:manage` | Stops it after this month, or undoes that |
| `GET /api/account-labels?includeArchived=` | Signed in (`company_settings:manage` for `includeArchived=true`) | The account labels, first to last: `[{ id, name, position, archived, inUse }]`. `inUse`: payments or site expenses are filed under it |
| `POST /api/account-labels` | `company_settings:manage` | `{ name }`: a new label, last in the list |
| `PUT /api/account-labels/{id}` | `company_settings:manage` | `{ name }`: renames it |
| `POST /api/account-labels/{id}/archive`, `/restore` | `company_settings:manage` | Stops it being picked, or brings it back last. Repeating either changes nothing |
| `DELETE /api/account-labels/{id}` | `company_settings:manage` | Removes a label nothing is filed under (`204`); one that payments or site expenses carry is `422 account_label_in_use` and can only be archived |
| `PUT /api/account-labels/order` | `company_settings:manage` | `{ ids }`: the new order of the labels that can be picked, every one once (`422 account_label_order_stale` otherwise); answers every label, archived ones included |
| `GET /api/project-types?includeArchived=` | Signed in (`company_settings:manage` for `includeArchived=true`) | The project types, first to last: `[{ id, name, position, archived, inUse }]` ([below](#project-types)) |
| `POST /api/project-types`, `PUT /api/project-types/{id}` | `company_settings:manage` | `{ name }`: a new type, last in the list, or a new name |
| `POST /api/project-types/{id}/archive`, `/restore`, `DELETE /api/project-types/{id}`, `PUT /api/project-types/order` | `company_settings:manage` | As the account labels: archive, restore, delete one no project has (`422 project_type_in_use`), reorder |
| `GET /api/company/overview?from=&to=` | `company:view` | Both domains and the company for a period (this month to date by default) |
| `GET /api/company/overview/monthly?months=13` or `?year=2026` | `company:view` | Revenue, costs, overhead, one-off expenses (`oneOffExpenses`), fixed salaries (`fixedSalaries`), paid leave (`paidLeave`), the overtime premium (`overtimePremium`), salary advances written off (`advanceWriteOffs`), advertising (`advertising`) and AI media (`aiMedia`) per month: the profit before company expenses, after overhead and one-offs, and the net profit after all of them, as the overview's (whole months; the last 1–36 months, or a year's months from January, up to this month in the current year; a future year, or one before 2000, is `400`) |
| `GET /api/company/reports/monthly?month=2026-11-01` | `company:view` and `financial:view` | The monthly company report as a PDF to print or keep ([below](#monthly-report)); this month's runs to today, a later month or a day other than the 1st is `400` |
| `GET /api/company/reports/annual?year=2026` | `company:view` and `financial:view` | The annual report of a calendar year as a PDF ([below](#annual-report)); this year's runs to today ("2026 to date"), a later year is `400` |
| `GET /api/company/calendar?year=2026` | `company:view` | The company calendar's year: each day with Design work or time off, `{ day, minutes, people, off }` (by the day each entry starts; `off` counts the people on granted time off that day, never on a holiday; a year before 2000 or after next year is `400`) ([below](#company-calendar)) |
| `GET /api/company/calendar/days/{day}` | `company:view` | One day's Design work: its holiday if any, the projects worked on with each person, the department the hours were logged in and every entry's times, the minutes per department, and who was on time off (`timeOff: [{ id, name, department, paid }]`) |
| `GET /api/company/salaries?month=YYYY-MM&domain=&role=&search=&page=&pageSize=` | `salary:view` | Everyone's pay for a month, totals per currency and a summary; `role` (super_admin, admin, employee) narrows it to one role |
| `GET /api/company/salaries/{userId}?month=YYYY-MM` | `salary:view` | How one person's pay adds up, and where their hours went (`projects`) |
| `GET /api/company/salaries/export?month=YYYY-MM&domain=&role=&search=` | `salary:view` | The filtered list as CSV, with a total per currency (10 a minute per user) |
| `GET /api/company/salaries/pdf?month=YYYY-MM&domain=&role=&search=` | `salary:view` | The same filtered list as a landscape PDF to print or keep, with a total per currency and the people with no pay set (10 a minute per user); see [documents.md](documents.md) |
| `GET /api/company/salary-advances?view=pending\|open\|closed&page=&pageSize=` | `salary_advance:manage` or `salary:view` | Salary advances in the caller's domains: `pending` requests oldest first, `open` ones still to pay back (leavers with something unsettled included) and `closed` ones (paid back, settled, declined, withdrawn, cancelled), newest first. `pending` by default; page size 1–100 |
| `GET /api/company/salary-advances/{id}` | `salary_advance:manage` or `salary:view` | One advance, with its months, what is repaid and left, and what the caller may do with it |
| `POST /api/company/salary-advances` | `salary_advance:manage` | `{ userId, amount, givenOn?, months: [{ month, amount }], note? }`: records an advance a super admin handed over without a request. Returns `201` |
| `POST /api/company/salary-advances/{id}/approve` | `salary_advance:manage` | `{ amount?, months: [{ month, amount }], note? }`: approves a pending request, for what was asked or less, and sets the months it comes off |
| `POST /api/company/salary-advances/{id}/decline` | `salary_advance:manage` | `{ note? }`: declines a pending request |
| `PUT /api/company/salary-advances/{id}/months` | `salary_advance:manage` | `{ months }`: changes the months still open (this one on) |
| `POST /api/company/salary-advances/{id}/cancel` | `salary_advance:manage` | `{ note? }`: cancels an advance given by mistake, in the month it was given |
| `POST /api/company/salary-advances/{id}/settle` | `salary_advance:manage` | `{ kind: "cash" \| "written_off", note? }`: closes what is left |
| `GET /api/company/project-pay?unit=week\|month\|quarter&date=&projectId=` | `salary:view` | What each Design project paid its people in a period |
| `GET /api/company/project-pay/export?…` | `salary:view` | The same as CSV, each project with its full code (10 a minute per user) |
| `POST /api/employees/{id}/hour-excuses` | `hours:excuse` | Excuses minutes, days or the whole month, paid or unpaid |
| `DELETE /api/hour-excuses/{id}` | `hours:excuse` | Removes an excuse (kept in history) |
| `GET /api/company/cash/{year}` | `company:view` and `financial:view` | The cash book's year: its opening (set, or last year's closing), who set it and why, and the year's adjustments. `404` before 2027 or past next year |
| `PUT /api/company/cash/{year}/opening` | the same and `financial:write` | `{ amount, reason }`: sets or changes what the year starts with (USD, below zero when owing), from 2027 to next year |
| `POST /api/company/cash/adjustments` | the same and `financial:write` | `{ day, amount, reason }`: money put in (above zero) or taken out (below zero), in USD, from 1 January 2027 to today. Returns `201` and the year |
| `DELETE /api/company/cash/adjustments/{id}` | the same and `financial:write` | Removes an adjustment (`204`) |

## Settings

- Until a super admin first saves them, `isSetUp` is false and the other values are defaults. A logo can be set before that; it creates the settings with no name, so they still read as not set up.
- The time zone comes from configuration (`Company:TimeZone`, default `Asia/Beirut`) and is shown, not edited: every calendar date in the system depends on it.
- The settings are cached and dropped when saved.
- **What Proton knows about the company:** the company facts Proton tells those each is for, saved and removed by holders of `company_settings:manage` in the Company section ([proton.md](proton.md#company-facts-15-december-2026)).

## Branding

The look of the app is a setting, so each company (each lead on the demo server) carries its own in its data, and a
demo reset brings it back with the rest. The settings return it as `branding`, and `GET /api/company/branding` as
`look`, before anyone signs in.

- **Name and logo**: the company's name (the client shows it wherever it names the product, falling back to
  "ID InDetails") and the logo, as above.
- **Theme**: `default` (the house teal) or `monochrome` (black and white, greys for charts and surfaces).
- **Orb**: `colour` (violet to pink) or `greyscale`.
- **Sign-in picture**: shown beside the sign-in form; none keeps the plain sign-in page.
- **Background mark**: shown faintly behind the home page in place of the company's own mark.

The defaults (`default`, `colour`, no pictures) are the app's own look, so nothing changes until a super admin sets
them in Settings. The pictures are uploads like the logo ([files.md](files.md)): anyone signed in can read them, and one
that is replaced or removed goes with the next cleanup. The install icons, favicon and installed app's name are not
settings: they come with the client's build.

**Proton** (15 Dec 2026) changes the theme and orb, or removes the sign-in picture or the background mark, through
`propose_company_branding` (CompanyRules, strong; removing a picture is typed with the company's name). New pictures and
the logo need an upload from a device, which Proton doesn't have ([proton.md](proton.md)).

## Account labels

One company-wide list of labels (`account_labels`: Concrete, Finishing and Permits are seeded) that payments and expenses are filed under. Super admins edit it in Settings; everyone signed in can read it. `Business/Company/AccountLabelRules.cs`:

- A name is trimmed, required and at most 40 characters. Names are unique whatever their case, archived labels included (`409 account_label_taken`).
- Archiving stops a label being picked but never removes it: what already carries it keeps it. Restoring puts it last.
- Only a label nothing is filed under (no payment, no site expense) can be deleted. One in use can only be archived, so no payment or expense ever loses its label; the database refuses it too (the foreign keys restrict). A deleted label's name is free again.
- Every change is an `account_label_changed` event (company level, `change` and `name` in the payload), so only `company:view` sees it in the feed.

## Project types

One company-wide list of project types (`project_types`), the kind of build a project is: Villa, Apartment building,
Apartment, Commercial, Hospitality, Interior, Landscape, Renovation and Other are seeded. Super admins edit it in
Settings (`company_settings:manage`); everyone signed in can read it (`GET /api/project-types`). It works exactly like
the account labels (`Business/Company/ProjectTypeRules.cs`):

- A name is trimmed, required and at most 60 characters, unique whatever its case (`409 project_type_taken`).
- Archiving stops a type being picked (`422 project_type_archived`) but a project that has it keeps it. Restoring puts
  it last.
- Only a type no project has can be deleted (`422 project_type_in_use`); one in use can only be archived.
- A new order lists every type that can be picked, once (`422 project_type_order_stale`).
- **Proton** (15 Dec 2026) reads them (`list_project_types`) and changes them through `propose_project_type`
  (CompanyRules, strong): types are named, not numbered, and renaming, archiving and deleting need the type's name typed
  on the card ([proton.md](proton.md)).

A project's type and area say what the company mostly builds. The social media area ranks the posts worth boosting by
it ([social-media.md](social-media.md#worth-boosting)), and Financial Intelligence will compare projects of the same type
and size.

## Working time

- A policy has working days (0 = Sunday … 6 = Saturday), start and end (minutes after midnight), a break, an overtime multiplier (1–5) and an overtime threshold (`overtimeThresholdHours`, 0–744; 0 is none): a salary's overtime is paid only past that many hours a month (below). Left out of a change, the threshold carries on from the working time in force that day. From 1 November 2026 it is 184 (the `OvertimeThreshold` migration added that working time).
- **The break is paid.** It only lowers the hours required on a day longer than 6 hours: a 9–5 day with a 60-minute break requires 7 hours and pays 8.
- **The break stays at 60 minutes** (19 November 2026, replacing decision 25's 0 from 1 December): employees log 7 hours, and the paid break goes to the day's projects. A day with its required hours logged shares the whole break by the in-hours minutes worked on each project, in whole minutes (the remainder to the project with the most of the day); a day logged in part shares that part (5 of 7 hours, 5/7 of it). The rest of a part-logged day's break is still paid: the company overview counts it with paid leave. Overtime takes no share. Production's 16–18 November, logged with a 0 break, had the padded hour trimmed from their 8-hour days.
- **The break counts in people's hours** (24 November 2026, from 1 December 2026, `WorkWeek.BreakCountsFrom`): a month expects each working day's whole span (8h on a 9–5, so 184h in a 23-day month); 7h logged inside the hours take the break, which is added to what they worked and carried by the day's projects; a full 9–5 logged inside the hours worked the break: 8h of normal work, no break and no overtime; 7h inside plus 1h after is the break taken and 1h of real overtime (9h counted). Time inside the hours is never overtime from then on. A short day counts the part of the break its projects carry, and the company covers the rest (counted as excused, so its shortfall is its required hours, as before). A whole missed day is short its 8h once, not 8h plus the break. Before 1 December the old rules stand (expected = required hours; time inside the hours past them is overtime).
- Policies are **dated**. The one in force on a day is the latest dated on or before it. A change starts today or later, never earlier, so past months never change (`400 working_time_in_past`). A change dated later than today can be replaced by setting the same date again. One already starting today can't (`422 working_time_already_changed`).
- Policies are cached and dropped whenever one changes.

## Company holidays

Days the whole company has off with pay (decided 2 December 2026). Super admins (`working_time:manage`) add them on the Company calendar page, from a month's view: a name and the days it covers, which need not follow each other. The rules are in `Business/Company/HolidayRules.cs`, the endpoints in `HolidayService` (tables `company_holidays` and `company_holiday_days`, [database.md](database.md)).

- **The days.** At most 31, each picked once, and none before 1 November 2026 (`400 holiday_too_early`): the first month with an overtime threshold, so marking hours as overtime (below) never adds cost to a project. A day belongs to one holiday at most (`422 holiday_day_taken`). A holiday can be added, changed or removed on any day from then, closed months included: pay follows at once, as when time off is changed.
- **Who it reaches.** Every Design employee whose schedule (or the company week) has the day as a working day. A holiday on a weekend, or on someone's own day off, changes nothing for them; there is no day in lieu. Admins, super admins and Execution's site staff are on a fixed salary, so a holiday changes nothing for them either.
- **Pay.** Each holiday reaches pay as a paid day excuse (`PayrollInputs`), so every rule for paid days off applies: nothing is expected that day (the hours ledger, the missed-hours alert and the log reminders skip it), the salary and the hourly rate stay the same (the month's paid hours still hold the day), the day counts toward the overtime threshold, and its pay is a company cost, counted in the overview's paid leave and never put on a project.
- **Over time off and excuses.** The holiday wins: time off and day excuses lose its days, so the day counts once and unpaid time off never deducts a holiday. Time off doesn't use a holiday up (`workingDays`, `daysTaken`), and time off made of holidays only has no working day (`400 time_off_no_working_day`). A holiday can't be excused by hand (`422 excuse_on_holiday`), and the salary detail no longer offers it among the days to excuse.
- **Hours on a holiday wait for approval**, exactly as on a day of time off ([time-off.md](time-off.md), "Hours and time off"): the save is kept as a blocked change of kind `work_entry_time_off` (`422 time_off_hours_held`, the message naming the holiday), the super admins are told (`time_off_hours`, with the holiday's name as `holiday` in the payload) and approve them as overtime or as normal hours, or turn them down. The holiday stays paid either way.
- **Hours already logged when a holiday is added become overtime**: adding a holiday, or a day to one, marks the Design employees' entries on its working days as overtime on a day off (the `time_off_overtime` mark). Removing the holiday, or a day of it, takes the mark off again unless the day is one of the person's time off. The form shows how many people that reaches first (`GET /api/holidays/hours`).
- **What people see.** `GET /api/me/schedule` says the day isn't a working day and carries the holiday's name (`day.holiday`); the salary detail lists the month's holidays on the person's working days (`holidays: [{ day, name }]`). Every change writes a `holiday_changed` activity event (company level, the change, name and days in the payload).
- **Who is told.** Adding, changing or removing a holiday tells every active staff member (each domain's people and every super admin) but whoever made the change: `holiday_added`, `holiday_changed` and `holiday_removed`, with the name and days ([notifications.md](notifications.md)). Clients are never told and never see holidays. In the web app the notification opens the staff Calendar, or the company calendar on the holiday's month for super admins; on the phone it opens the notifications list.
- **A day can start at an hour** (decided 10 December 2026): `starts: [{ day, minute }]`, minutes after midnight on the quarter hour, for some of the holiday's days (`400 validation_failed` otherwise); the others are whole days. Before the hour it is a normal working day; from it, the part of each person's own schedule left is paid holiday hours (`PersonCalendar.HolidayMinutesOn`). With a 1 PM start, a 9 to 5 works 9 to 1 (no break: it is under six hours) and has 4 hours paid; 8 to 2 has one hour; a day ending before 1 PM has none and one starting after it is all holiday. The holiday hours are never short, count toward the overtime threshold and are paid leave. The ledger expects the day until the hour (`ExpectedHoursOn`), so time off and hand excuses that day cover only that part (unpaid time off deducts only it); the day can be excused by hand. Hours reaching past the hour wait for approval and are marked as overtime when the holiday is added, and an entry approved as overtime is overtime only from the hour (`Overtime.Of`). Changing a day's hour re-marks its hours. The holiday's response, notifications, activity and the salary detail's holidays carry the start (`starts`, `startMinute`).
- **Proton** reads the holidays (`list_holidays`) and the company calendar (`get_company_calendar`), opens it (`open_surface holidays`), and since 15 Dec 2026 adds, changes and removes holidays through `propose_holiday` for holders of `working_time:manage`: a strong card naming the holiday, with how many people already logged hours on the days that change ([proton.md](proton.md)).
- **Cache.** The holidays are cached for 10 minutes and dropped on every change (`HolidayCalendar`).
- **The phone app (follow-up).** The phone app's Today card doesn't show holidays yet. `GET /api/me/schedule` already carries them (`day.isWorkingDay` false and `day.holiday` the holiday's name), so the phone can say a holiday expects nothing and keep the log reminder away, as the web Today card does; a holiday push opens the notifications list until the phone has a calendar to open. Nothing is changed in the phone repo for this.

## Personal schedules

- A schedule lists the person's working days, each one span within the day (at least 30 minutes). A weekday not listed is a day off. Setting `followsDefault` returns them to the company week.
- The same dating rules as the company week apply: from today or later, and a future change can be replaced.
- The break always comes from the company policy.
- People outside the caller's domains read as `404`. Deactivated accounts can't be changed. Changing a super admin's schedule also needs `employee:invite_super_admin`.

## Company overhead

`Business/Company/OverheadRules.cs`:

- A line has a name, a **category** (`groupId`), a currency (USD or LBP) and a monthly amount.
- **Categories** (`overhead_groups`) are listed first to last, "Other" always last. Thirteen are seeded (Software & services, Operating costs, Rent & utilities, Internet & phone, Marketing & advertising, Professional fees, Insurance, Office supplies, Equipment & maintenance, Vehicles & transport, Bank fees, Taxes & licences, Training & memberships) and then Other. Lines made before categories existed are in Software & services or Operating costs, as their old group was.
  - Whoever holds `overhead_category:manage` adds, renames or removes one (`403` for anyone else, `overhead:manage` included). A new one goes before Other. Names are unique, whatever their case (`409 overhead_group_exists`), and at most 60 characters.
  - One that any line or one-off expense uses, past ones included, can't be removed (`422 overhead_group_in_use`): move them first. A line put in a category that no longer exists is `400 overhead_group_not_found`.
- It is charged **in full** for every month from its start month to its end month.
- **Amount changes are dated** from the first of a month, this month or later, and never before a later change that already exists. Past months keep their cost. A change for a month that already has one replaces it.
- **Changing the currency** applies from the first of a month, this month or later (`400 overhead_same_currency` when it doesn't change, `422 overhead_already_cancelled` on a cancelled line). A line already charged before that month ends the month before, and a new line with the same name and category takes over in the new currency, so past months keep theirs. A line not charged before it just changes, with the new amount throughout.
- **Cancelling** ends the line at the end of this month. It can be resumed until that date passes; after that, add a new line. A line that hasn't started yet is removed instead (`204`).
- **Totals are per currency** and never converted.
- Every change writes an `overhead_*` activity event (company level, no domain), with the amount in the `amount` column.

### One-off expenses

A company cost paid once (a refrigerator, a repair), beside the recurring lines above. `Business/Company/OneOffExpenseRules.cs`:

- It has a name (up to 150 characters), a **category** (the same `overhead_groups`), a currency (USD or LBP), an amount above zero and the **day it was spent** (`spentOn`). It belongs to the company, never a project or a domain.
- It counts **in full on its day** (like a project cost), not spread over the month. Totals are per currency in the list and never converted; the overview converts each one at the rate of its own day.
- **The day** is from the 1st of the current company month up to today (`400 one_off_outside_this_month`, field `spentOn`).
- **Closed months are locked.** It can be changed or removed only while its day is in the current company month (`422 one_off_locked`), and a change must still pass the rule above. So a past month's profit never moves.
- A category that doesn't exist is `400 overhead_group_not_found`; a category any one-off uses can't be removed (`422 overhead_group_in_use`), and the categories list counts one-offs among its lines. An unknown id is `404`.
- The list answers `month` (the first of it), `isOpen` (it is the current month), the items newest day first (`spentOn`, then id), and a total per currency. Each item says `canEdit`: the caller holds `overhead:manage` and its month is open. A future month is `400`.
- Every change writes an `overhead_one_off_added`, `overhead_one_off_changed` or `overhead_one_off_removed` activity event (company level, no domain, subject type `one_off_expense`), with the amount in the `amount` column (and, for a change, the amount before it in `prev_amount`); the name, currency, day and category are in the payload. They show in the feed's Company group, like the `overhead_*` events.
- Proton lists them, and adds, changes and removes them ([proton.md](proton.md)).

## Salaries

Always calculated from the records, never stored (`Business/Payroll/`). The month defaults to this one and can't be in the future.

**Who is listed:** every person with a pay record who was employed on some day of the month (a period of employment overlapping it, see [employees.md](employees.md#deactivating-and-reactivating)), in the caller's domains. Super admins appear only if they have pay and the caller sees both domains. People who joined after the month, left before it, or were away all of it are left out. The list, the detail, the CSV, the totals and the month-end short-hours alert all follow this. People of the filtered list who had joined by then but have no pay set are named in `withoutPay`, so a missing salary shows.

**The year** (`GET /api/company/salaries/year?year=&domain=&role=&search=`, `salary:view`): what each person is owed in every month of the year up to this month (each month as the list works it out: the salary in force and the total), and a total per month and currency. This year by default; never a future year (`400 salary_month_in_future`).

**Leavers:** a person's final month ends on their last working day (included). Monthly pay is pro-rated to it the way a joining month is (`leftOn` on the row, and `workingDaysPaid` of `workingDays`), and their hours ledger ends there too, so the month counts as closed for them once they have left. Someone taken back later isn't paid, or counted short, for the days they were away between two periods: a month partly away is pro-rated, a month wholly away isn't listed.

**Salary advances** ([below](#salary-advances)) change no pay: a row's `total`, the hourly rate and the overtime are the same with or without one. They only come off what is handed over:
- A row has `advanceRepayment` (what comes off this month for the person's advances; null when nothing does) and `toHandOver`: the month's pay less the advance, never below 0. The pay is `fullMonthEstimate ?? total` while the month runs, otherwise `total`, so `toHandOver` = max(0, base − advance).
- `totals[]` carry `advanceRepayment` (0 when nothing comes off) and `toHandOver`, per currency, as the rows add up.
- The response's `advances` is a summary for the caller's domains: `pending` (requests waiting for a decision), `left` (what is still to pay back, per currency) and `unsettled` (people who left with something still to settle).
- The detail's `advances` lists the person's advances that are waiting, open or come off that month, as `GET /api/company/salary-advances/{id}` shows them.
- The CSV and the PDF add an "Advance" and a "To hand over" column. The PDF adds them only when someone listed has an advance, narrowing the other columns to fit ([documents.md](documents.md)).

**Each row** also says the month's pay as a monthly amount (`monthlyPay`: the salary) and, while a salaried month runs, what is earned so far (`earnedSoFar`) beside what the month comes to as things stand (`fullMonthEstimate`); once a month has closed, `earnedSoFar` is the total. The totals carry `earnedSoFar` too (`Business/Payroll/MyTime.cs`, `EstimateOf`):
- `earnedSoFar` is the salary accrued so far plus overtime pay. It accrues with the hours required so far (required so far ÷ the whole month's) where the hours ledger applies, otherwise with the working days passed (none on the 1st).
- `fullMonthEstimate` is the salary plus overtime so far, less what would be deducted if the month closed as short as it is now: the shortfall plus the paid break of each whole missed day, at the hourly rate, exactly as a closed month deducts it (`SalaryCalculator.ShortfallMinutes`).

**Pay is per day** (15 Nov 2026). Each working day someone was employed earns the salary in force that day × its paid minutes ÷ the month's paid minutes, so a month on one salary pays exactly it, and a month with a pay change is split at the day it starts (`parts` in the detail: each stretch's days, salary, overtime rate and pay; `payChanged` on the row). An hour of a day is its salary ÷ the month's paid hours (`PayRules.HourlyRate`), so the salary stays fixed whatever the month's length. What has a day of its own is priced at that day's salary: work, overtime (at the overtime rate of its day's pay × the multiplier), and each day off, paid or unpaid. What has no day (the shortfall, excused or unpaid minutes) is priced at the month's blended rate, `hourlyRate`: the paid days' rates weighted by their paid hours. The row's `amount` and `overtimeRate` are the pay in force at the end of the month (today while it runs), and the month is paid in its currency: a currency change starts on the 1st, and a day on pay in another currency (an old mid-month change) is paid on the month's. Overtime is paid at the pay's overtime rate: the salary ÷ the overtime threshold's hours (184) unless an admin set another with the pay. See [employees.md](employees.md#pay).

So a Design salary's month is its project labour (every logged hour and the shared part of each paid break at its day's rate) plus paid leave (with the unshared part of part-logged days' breaks) plus the overtime premium, to the cent but for the 4-decimal hourly rate. In a month with both a pay change and a shortfall or unpaid minutes, those minutes are deducted at the blended rate, so the two can differ by them × (the blended rate − their day's rate).

**Overtime** (`Overtime.cs`), day by day, using the person's schedule or the company week in force that day:
- all time on a day off;
- time before the day's start or after its end;
- time within hours beyond the day's required hours, taken from the latest work of the day.

**The hours ledger** (`HoursLedger.cs`) applies to Design employees only, from the day they joined, and up to yesterday while the month is in progress. The work counted against it stops there too (`SalaryCalculator.SoFar`, 21 December 2026), so a running month's in-hours, made-up and overtime figures cover the same days as its expected hours and today's work counts once today has ended; before, today's work counted against expected hours that stopped at yesterday, hiding a shortfall and the overtime that made it up:
- *Expected* is the required hours of every working day; from 1 December 2026 their whole span, the break included, with the break taken added to what was worked, the company's part of a short day's break counted as excused, and excused minutes bringing their share of the break (3 of 7 hours, 26 minutes of an hour's break; `HoursLedger.BreakShareOf`) (`HoursLedger.Result.Breaks`, `BreaksCovered`).
- Each salary row gives `expectedMinutes` (up to yesterday while the month runs) and `expectedFullMonthMinutes`, what the whole month's working days ask for from the day they joined (`MyTime.ExpectedFullMonth`); the summary sums both.
- *Excused* minutes and days (paid or not) reduce what is owed; a whole-month excuse clears it. Days of granted time off count as excused days ([time-off.md](time-off.md)), and so do company holidays ([above](#company-holidays)).
- Overtime first *makes up* any shortfall, taken from the month's overtime in date order; the rest is paid as overtime. Which short days it covered, the oldest first, is only shown, never priced (`MadeUpDays.cs`, [me.md](me.md), "My short days").
- A closed month still short is *flagged*; the month in progress is *behind*.

**The overtime threshold** (decision 26, from 1 November 2026): a salary's overtime is paid only for the hours counted past the month's threshold.
- *Threshold:* the working time's `overtimeThresholdHours` in force on the month's first day (184), or the month's expected hours on the person's calendar if those are more, so overtime is only paid once the month's own hours are done. It is fixed: joining or leaving mid-month doesn't lower it, so a joiner rarely reaches it.
- *Counted:* every minute logged, normal or overtime, plus the break taken each day from 1 December 2026 (none on a full 9–5 logged, which worked it), plus paid excuses (minutes, days at their required hours, a whole month at its expected hours) and paid time off (its working days, as paid day excuses). Unpaid excuses and unpaid time off don't count.
- *Paid:* what is counted past the threshold, taken from the month's latest overtime first, and never more than the overtime left after making up a short month. It is paid at the pay's overtime rate × the multiplier of its day. The month in progress pays it as soon as the running total passes the threshold.
- Overtime still *makes up* a short month first, so deductions are unchanged; anyone past the threshold isn't short.
- *Not for* fixed salaries (no overtime). A threshold of 0 turns it off: all overtime is paid as before, as in October 2026 and earlier.
- *Hours on a day of time off* approved as overtime (26 Nov 2026) are overtime minute for minute, and counted and paid under the threshold like any other overtime; approved as normal hours they are counted like any other logged hour ([time-off.md](time-off.md), "Hours and time off").
- *Who sees it:* Salaries only. Rows carry `overtimeMinutes` (overtime logged, after making up), `overtimePaidMinutes` (paid past the threshold), `overtimeThresholdMinutes` and `countedMinutes` (null where no threshold applies); the detail's `overtimeWork[].paidMinutes` says which entries were paid; the CSV has both "Overtime" and "Overtime paid". Employees see their overtime exactly as before (My work, the Overtime panel, Hours balance), with no pay.
- *Projects:* the premium is paid for the month as a whole, a company cost, so a salary paid past a threshold puts no overtime premium on projects: project cost, Project pay and the hours by project on Salaries price all its hours at the hourly rate (`EntrySplit.NoPremium`). The company overview takes the premium off its net profit (`overtimePremium`, below).

**Pay** (`SalaryCalculator.cs`), a monthly salary for everyone:
- The salary, pro-rated on the paid hours of the person's own working days if they joined or left mid-month, plus overtime at the overtime rate × the multiplier in force that day (only past the overtime threshold from 1 November 2026, above).
  - In a closed, flagged month the shortfall is deducted at the month's hourly rate, so a whole missed day costs exactly its share of the salary. Whole missed days still owed also lose their paid break, so each costs the full paid day (8h on a 9–5 day; from 1 December 2026 the shortfall already holds the break, so it is not added twice); a partly made-up remainder costs only its hours. Example: 21 missed days with one hour made up is 20 whole days (8h each) plus 6h.
  - Unpaid excuses are deducted too: unpaid minutes at the hourly rate, each unpaid day off as the full paid day, an unpaid whole month as the whole salary. The deduction never exceeds the salary.
  - Time off is read as day excuses: a paid day off changes nothing, and each working day of unpaid time off is deducted as the full paid day.
- Execution staff don't log hours: they are paid their salary.
- **Admins and super admins** are paid a fixed monthly salary, required when they are invited. They log no hours, so their pay never depends on hours: any logged before that rule earn no overtime or paid breaks (and count as normal hours on Project pay). It is pro-rated on their working days in a month they join or leave, and unpaid excuses are deducted, as for anyone on a salary. Their rows say hours aren't tracked (`tracksHours` is true for Design employees only). Their salaries are a company cost: they come off the company's net profit (below), and any hours they logged in those months cost their projects nothing, so their pay is never counted twice.
- **Role changes go by month.** A month in which someone was an admin or super admin on any day is paid as a fixed salary, whatever their role is now: no hours ledger, no overtime, and their hours that month cost projects nothing (`RoleHistory.FixedSalaryMonth`). So the month of a promotion is fixed from its first day, a demoted admin keeps the fixed salary until the month ends, and employee rules start on the 1st of the next month. The months before a promotion keep their own role: promoting or demoting someone never changes their past months on Salaries, Project pay, project cost or the company overview. The role on each day comes from the recorded changes (`role_changed`, `role_auto_promoted`, `role_auto_demoted`, in the company time zone). A month's salary is the pay in force at its end, so a pay change made on the day of a promotion sets that month's fixed salary.
- Totals are per currency and never converted.

**Excuses:** `kind` is `minutes` (with `minutes`), `days` (with days of that month) or `whole_month`; `isPaid` defaults to true; the note defaults by kind. Never for a future month (`400 excuse_month_in_future`). Removing one is a soft delete. A day inside granted time off can't be excused, nor a month holding any excused whole (`422 excuse_on_time_off`). Logging work where an excuse stood in for it makes the excuse give way (see [design.md](design.md), work gives way to an excuse it replaces).

**Time off** ([time-off.md](time-off.md)) is decided on its own page, not here. Its working days reach the calculator as day excuses (`SalaryCalculator.Excuse.TimeOff`), so the ledger, the missed-hours checks, the log reminders, the overtime threshold and the unpaid deduction apply unchanged. Unlike an excuse, it may be for a future month. The salary detail carries a read-only `timeOff` list (`requestId`, `firstDay`, `lastDay`, `isPaid` and `days`, its working days in the month) beside `excuses`, and `timeOffPay`.

**Where the hours went** (the detail's `projects`): the month's work grouped by project, most time first: entries, hours within schedule, overtime that made up a shortfall, the rest of the overtime, and what those hours were paid, as Project pay prices them (below). Paid breaks and deductions belong to no project, so the rows don't add up to the salary. A person paid in two currencies in the month has a row per currency. Empty for people who don't log hours.

**Export:** UTF-8 CSV with a BOM. Values that start with `=`, `+`, `-` or `@` are prefixed with `'` so spreadsheets don't run them as formulas.

## Salary advances

Part of someone's pay handed over early. It comes off what they are handed in the months chosen for it. The rules are `Business/Payroll/AdvanceRules.cs` (pure) and `SalaryAdvanceService`; an advance is a `salary_advances` row with a `salary_advance_repayments` row for each month it plans to take from ([database.md](database.md)).

**What never changes.** An advance changes when cash leaves, not what anything costs: what a person earns in a month, the hourly rate, overtime, deductions, project labour cost, Project pay, Financials, the profit floor and every figure of the company overview stay as they were. The only cost is an advance **written off** (below), a company expense on its day. Salaries shows what comes off each month and what is left to hand over ([above](#salaries)).

**Who asks.** Anyone with pay set today (employees, site staff, admins, super admins), from `/api/me/salary-advances` ([me.md](me.md#my-salary-advances)): an amount and a reason, in the currency of their pay, with no account label. The form never shows or checks their pay, so the cap is checked when a request is approved. A person has one pending request at a time (`422 salary_advance_pending`) and none while an earlier advance still has something to pay back (`422 salary_advance_open`); with no pay set it is `422 salary_advance_no_pay`. They can withdraw a pending request.

**Who gives and decides.** Holders of `salary_advance:manage`, a company permission super admins hold by default ([authorization.md](authorization.md)). Reading the list and one advance is also open to `salary:view`.
- A holder approves a request (for what was asked or less, never more: `400 salary_advance_more_than_asked`, and with the months it comes off), declines it, or **records** an advance directly, for cash already handed over: the person, the amount, the day given, the months and a note.
- Nobody gives or decides their own (`403 employee_change_not_allowed`), and a super admin's needs someone who also holds `employee:invite_super_admin` (`403 forbidden`).
- Holders see and decide only people of the domains they can see; anyone else's advance reads as `404`.
- The person and then the advance are locked (`SELECT … FOR UPDATE`), always in that order, so two decisions at once run one after the other and the first wins (`422 salary_advance_decided` for the second); a request, an approval and a recording can't overlap.
- A recorded advance for someone with a request waiting is `422 salary_advance_pending`: decide that request instead.

**The cap.** An advance is at most the person's monthly pay as Salaries shows it (`monthlyPay`: the salary), and so is each month's repayment (`422 salary_advance_over_pay`). With no pay set today nothing can be approved or recorded (`422 salary_advance_no_pay`).

**One at a time.** An advance is open while it is given, not settled and has something left once the months before this one are counted. Asking, approving or recording for someone with an open one is `422 salary_advance_open`; a new one waits until the last has been paid back, settled or cancelled.

**The months.** The advance comes off in one to twelve months:
- each is the first day of a month, from the month it was given in (this month for an approval) to within twelve months of it, chosen once, above zero to the cent, and none above the monthly pay;
- together they add up to the amount (`400 salary_advance_months_total`); any other fault is `400 salary_advance_months_invalid`;
- a recorded advance's `givenOn` is from the first of this month up to today, today when left out (`400 salary_advance_given_on`), and its months start at its month.

**How each month takes its share** (`AdvanceRules.Repayments`, worked out from what Salaries says each month pays, never stored):
- A month takes what is planned for it plus what earlier months couldn't take, but never more than that month's pay (the full-month estimate while it runs, `total` once closed, rounded down to the cent). Whatever didn't fit moves on to the next month by itself, past the last planned month if need be, until it is paid.
- In a month the person's employment ended in, everything left is due, up to the final pay.
- The month an advance is settled in still takes its share (a leaver's final pay first), never more than the settlement left to it; nothing comes off after it.
- Several advances of one person are taken oldest first from each month's pay.
- A month paid in another currency, or one the person wasn't employed in, gives nothing: the share moves on. A month something is due in with no pay worked out is reported as missing until the pay is given.
- The month in progress shows its share as things stand; it is final once the month closes.

**Changing and closing.** Only a given advance that isn't settled can be changed (`422 salary_advance_closed` otherwise).
- **Months** (`PUT …/months`): the open months (this one on) are replaced, and must add up to what the closed months didn't plan (`422 salary_advance_nothing_left` when every planned month has closed: what they couldn't take moves on by itself, or can be settled). Closed months never change.
- **Cancel:** an advance given by mistake, only in the month it was given (`422 salary_advance_cancel_closed`). Nothing is repaid and the person can ask again.
- **Settle** (`cash` or `written_off`): closes what is left after this month's share, as things stand: the amount less what every month up to this one took (`422 salary_advance_nothing_left` with nothing left). This month still takes its share, so a leaver's final pay comes first, and nothing comes off pay after it; the person can ask again. Paid in cash changes no company figure. **Written off** is a company expense on the day it was settled, in the advance's currency, converted at that day's rate ([Company overview](#company-overview)); it is never put on a project.

**Leaving.** In the last month everything left comes due, up to the final pay. Whatever is still left stays open, and deactivating someone with an advance still to pay back sends `salary_advance_unsettled` to the other holders of the permission ([notifications.md](notifications.md)). The advance shows `unsettled` until a super admin marks it repaid in cash or writes it off. Someone taken back before it is settled keeps it, and a super admin can set months to take it from their new pay ([employees.md](employees.md#deactivating-and-reactivating)).

**What is seen.** Super admins see every field of an advance: who asked or recorded it, who decided it, who settled it, what each closed month took (`taken`), what is repaid and left, `behind` (a closed month couldn't take all it was due), `unsettled` and what the caller may do (`canDecide`, `canChange`, `canCancel`). The person sees their own list only ([me.md](me.md#my-salary-advances)). Nothing in the activity feed or a notification carries an amount.

**Activity and notifications.** Each step writes a company-level activity event with no amount, like `pay_changed`: `salary_advance_requested`, `_withdrawn`, `_approved`, `_declined`, `_recorded`, `_months_changed`, `_cancelled` and `_settled` (subject type `user`, the person; the advance and its status in the payload). Only people with `salary:view` or `salary_advance:manage` see them in the feed. The six notifications are in [notifications.md](notifications.md).

**Proton** never reads or proposes advances: pay amounts never reach it ([proton.md](proton.md)).

**Errors:**

| Status and code | When |
|---|---|
| `422 salary_advance_no_pay` | The person has no pay set today |
| `422 salary_advance_pending` | A request is already waiting |
| `422 salary_advance_open` | The last advance isn't paid back yet |
| `422 salary_advance_decided` | The request was already decided or withdrawn |
| `422 salary_advance_over_pay` | The advance, or a month's repayment, is above the monthly pay |
| `400 salary_advance_more_than_asked` | An approval above what was asked (field `amount`) |
| `400 salary_advance_months_invalid` | No months, more than twelve, before the first allowed month, too far ahead, repeated, or not above zero (field `months`) |
| `400 salary_advance_months_total` | The months don't add up to what is to be paid back (field `months`) |
| `400 salary_advance_given_on` | A recorded day outside the first of this month to today (field `givenOn`) |
| `422 salary_advance_closed` | The advance is settled, cancelled or wasn't given |
| `422 salary_advance_nothing_left` | Every planned month has closed, or nothing is left to settle |
| `422 salary_advance_cancel_closed` | The month it was given in has closed |
| `403 employee_change_not_allowed` | Giving or deciding one's own advance |
| `403 forbidden` | A super admin's advance without `employee:invite_super_admin`, or an endpoint without `salary_advance:manage` |
| `404 not_found` | Unknown, or another person's advance (their own list), or one outside the caller's domains |

## Company overview

Always calculated, from the shared finance calculator (`Business/Finance/`), in USD. Each domain's money comes from the same batch load as its Financials page (`MoneyRollup`): revenue, cost, profit and margin from the same period calculation (`PeriodMoney.Of`, see [finance.md](finance.md#rules)), outstanding from the billing rule (`ProjectBilling`). So the overview and a domain's Financials summary agree to the cent for the same days.

- **Period:** `from` and `to` are company dates, both included. `to` defaults to today and is never later; `from` defaults to the first of `to`'s month.
- **Revenue** is the money received in the period, each payment on the day it arrived, so profit moves as soon as a payment is recorded or a cost is added. Expected revenue (what projects agreed) isn't shown here; the domains' summaries have it ([finance.md](finance.md)).
- **Cost:** every project cost dated inside the period, converted at the rate of its day. Costs with no rate that day are listed per domain in `unconvertedCosts[]`, never counted as 0.
- **Invoices** are issued, live ones (drafts aren't counted here), converted at the rate of their issue day. Those with no rate are left out of invoiced and outstanding and listed per currency in `unconvertedInvoices[]`, per domain and for the company.
- **Per domain:** revenue, cost, profit (revenue less the cost total rounded once) and margin; projects with work or costs in the period and active projects; active employees and who logged work; clients served and all clients; invoiced (issued in the period), collected (the period's payments net of TVA, the same as revenue) and outstanding today.
- **Company:** both domains' profit (`grossProfit`, the domains' profits added up) less its **expenses** (`expenses`): the **company overhead**, charged by the calendar days of each month the period covers and converted at the rate on the first of the month, the **one-off expenses** (below), the **fixed salaries**, **paid leave**, the **overtime premium**, **salary advances written off**, **advertising** and **AI media**. `netProfit` is `grossProfit` less `expenses`, so the client never adds them up. Each counts the pay of its months, as Salaries works it out, for the share of the month's calendar days the period covers, converted at the rate on the first of the month. Overhead or salaries with no rate for their month, and one-offs with none on their day, are listed as unconverted instead of being added in.
  - **One-off expenses** (`oneOffExpenses`, `unconvertedOneOffExpenses`): the one-offs spent from `from` to `to`, each in full on its day and converted at the rate in force on that day, the rate lookup the project costs use. A closed month's figure never changes, because a one-off can't be changed once its month has closed.
  - **Fixed salaries** (`fixedSalaries`): the pay of everyone on a pure monthly salary who logs no hours, so no project carries it: admins and super admins (any month they held that role on a day, see above) and Execution's site staff (employees outside Design). Someone promoted on Monday 16 February 2026 has all of February as a fixed salary: the whole February salary is a company cost, and none of their February hours cost projects anything. Their months before February stay employee months. `adminSalaries` (and `unconvertedAdminSalaries`) carry the same figure under its old name for the phone app, until it moves.
  - **Paid leave** (`paidLeave`): what Design staff were paid for paid time off (`SalaryCalculator.PaidLeavePay`). It is the paid excused minutes and each paid day off (approved time off included) at its full paid day, at the month's hourly rate, as unpaid ones are deducted; a whole month off with pay is the month's base pay. Nothing is logged for it, so no project carries it.
  - **Overtime premium** (`overtimePremium`): what Design salaries paid for overtime past the month's threshold (above) beyond the hourly rate: the overtime pay less those minutes at the hourly rate (`SalaryCalculator.OvertimePremium`). Projects carry every logged hour of such a month at the hourly rate, so the rest reaches no project. Months with no threshold (before November 2026), hourly pay and fixed salaries have none: their overtime is on projects, or there is none.
  - **Advertising** (`advertising`, `unconvertedAdvertising`): what the company's Facebook and Instagram ads spent from `from` to `to`, as read from Meta each day (`social_ad_metrics`), each day converted at its rate; a day in a currency with no rate is listed as unconverted. It is part of `expenses` and comes off `netProfit`. No project carries an ad ([social-media.md](social-media.md#ads)).
  - **AI media** (`aiMedia`, decided 15 December 2026): what Higgsfield charged for the media made for social posts, each job on the company day it was asked for, from `from` to `to`, in dollars. Jobs still queued or being made, and those that failed or were refused, cost nothing yet. It is part of `expenses` and comes off `netProfit`; no project carries it ([social-media.md](social-media.md#spending-and-the-cap)).
  - **Advance write-offs** (`advanceWriteOffs`, `unconvertedAdvanceWriteOffs`): the salary advances written off (settled as `written_off`) from `from` to `to`, each in full on the day it was settled and converted at the rate in force that day, as one-off expenses are. It is part of `expenses` and comes off `netProfit`. Nothing else about an advance reaches the overview: a given advance, its repayments and a cash settlement change no figure ([Salary advances](#salary-advances)).
  - Design employees' other labour is already in the domains' costs, through their hours.
  - Payroll takes each person's current domain for past months too (no dated record of domain moves), as Salaries does.
- **Monthly:** each month's revenue (money received), labour, expenses, site expenses (`materials` in the JSON), ground labour, overhead and one-off expenses (`oneOffExpenses`), with the profit before company expenses, after overhead and one-offs (`profitAfterOverhead`), and the net profit after all of them, which takes off the month's advance write-offs (`advanceWriteOffs`, each at the rate of the day it was settled) advertising (`advertising`, each day at its rate) and AI media (`aiMedia`) as well. This feeds the chart on the company expenses page, a year at a time.
  - Each domain's month is worked out as its Financials monthly chart works it out, and `profitBeforeOverhead` adds up the domains' profits (each one's received less its cost total rounded once). So a whole month's `profitBeforeOverhead` equals the overview's `grossProfit` for that month to the cent.
  - Each cost column is the domains' costs of that source added up, then rounded. As on the domain charts, the rounded columns can add up to a few cents away from revenue − profit.

## Company calendar

A page of the company area (`company:view`, decided 3 December 2026): a year of Design work across every project, each day shaded green by the hours logged on it, the company holidays in red, and the days someone was on time off in yellow (half green, half yellow when hours were logged too). Execution logs no hours, so it has none here. Opening a month shows it alone, with **Add holiday** for super admins (`working_time:manage`); opening a day shows it as the project Timeline's day does, across every project: a lane per department, each entry a card at its real time in its project's colour, with who was on time off (`CompanyCalendarService`). Time off counts on each day a granted request took (`TimeOffRules.Period.LastTaken`), weekends included; a holiday wins over it. An entry counts on the company day it starts, as in Log work, and its department is the one it was logged in (`work_entries.team_id`).

## Monthly report

A PDF of one month for the super admins (`company:view` and `financial:view`, decided 8 December 2026), made on the
company area's Reports page, where it can be printed or downloaded. Black and white, for printing; internal, so it has no
watermark. `MonthlyReportService` gathers it from what the app already counts, and `MonthlyReportPdf` lays it out:

1. **At a glance:** revenue, gross profit, net profit and what clients owe, the month's findings in a few lines
   (`MonthlyReportRules.Insights`) and a chart of revenue and net profit over up to 13 months.
2. **Profit and loss:** the company overview's lines for the month, the month before, the change and the average month
   of the trend; collected beside earned by progress over six months; and the year to date.
3. **The two businesses:** each one's revenue, cost, profit and margin; every project's money in the month
   (`ProjectPeriodsAsync`: received, cost, profit), the best and any at a loss; Design's hours by department and its
   highest labour costs.
4. **Cash and what clients owe:** Design's invoiced and collected over six months, what clients owe by how late it is
   (as of the day the report is made), the overdue invoices, and what to watch next month (`MonthlyReportRules.Watch`).

**Earned by progress** is the one new figure, an estimate: each client project's agreed value as it stands now, times
how far its progress moved past the furthest it had come before (its `progress_set` events). A drop in progress
(requirements added) earns nothing back and isn't counted twice when progress climbs again, so it is never negative. A
variation order agreed later counts for the earlier months too.

Nothing is stored: a report made again later may differ, since rates, pay changes and holidays can change past months.

## Annual report

The year's PDF beside the monthly one, on the same Reports page (decided 8 December 2026): a **calendar year**, and the
year in progress too, as "2026 to date", running to today. Same readers, same black and white. `AnnualReportService`
gathers it and `AnnualReportPdf` lays it out (the chart and number formats are shared, `ReportParts`):

1. **At a glance:** revenue against the same span of last year, gross and net profit, what clients owe; the year's
   findings (`AnnualReportRules.Insights`: the year against last year, the best and weakest months, the business that
   carried it, collected against earned, the best project, Design's hours); the year's months in a chart.
2. **Month by month:** revenue, direct costs, gross profit, company expenses, net profit and margin for each month and
   the year; every overview line by quarter; and the year against the same months of last year, compared only when the
   app has revenue for at least three quarters of them (`AnnualReportRules.Comparable`); otherwise the report says there
   is too little of last year to compare with. The year's totals are the sums of its months: in the year in progress,
   this month counts whole, as its own row does.
3. **The businesses by quarter:** received, cost, profit, margin and earned by progress (`ProgressEarnings`, the
   monthly estimate over each quarter).
4. **Projects and clients of the year:** the projects that left the most and any at a loss (`ProjectPeriodsAsync`
   over the year), and the clients by what they paid in the year.
5. **People:** Design's hours by month and the highest labour costs of the year.
6. **Cash:** Design's invoiced and collected by month, what clients owe by age (as of the day it is made), overdue
   invoices and what to follow up (`AnnualReportRules.FollowUps`).

7. **Company cash** (from 2027, see [Cash book](#cash-book)): the opening, money in and out and the balance, a chart
   of each month's net and the balance, money in and out by month, where the money went, the adjustments, and a few
   findings (`CompanyCashRules.Insights`). Left out before 2027 and while a year has no opening.

## Cash book

The company's own money, year by year (owner decisions, 10 December 2026), kept in the annual report rather than as a
page. It starts in **2027**: 2026 has too many projects not yet in the app.

- **Opening:** a year starts with last year's closing balance. A super admin sets the first (2027's, worked out by the
  company at the end of 2026) and may set any later one over the carried figure, always with a reason
  (`company_cash_openings`, one row per year).
- **Adjustments:** money put in or taken out that is neither income nor a cost (an owner bringing money in), dated, in
  USD, with a reason (`company_cash_adjustments`). Money the CEOs take for themselves is a one-off company expense, not
  an adjustment.
- **Money in:** Design's client payments (with TVA, cash in hand), the supervision taken from Execution sites, advances
  paid back in cash, and money put in.
- **Money out:** the salaries handed over (Salaries' "to hand over": less what came off for advances), overhead lines,
  one-off expenses, advances given, Design's project expenses, and money taken out.
- **Left out:** Execution sites' own accounts (their clients' payments, site expenses, ground labour, pocket money);
  only the supervision taken from them reaches the company.
- **Whole months:** the year in progress runs to the end of last month. Other currencies are converted at their day's
  rate (overhead and salaries at the month's); amounts with no rate are listed apart.

`CompanyCashService` builds it from the records above; `CompanyCashRules` holds the rules (first year, carrying the
balance, checks, where the money went, findings). Settings › Finance edits it.

## Project pay

What each Design project paid its people in a week, month or quarter (`Business/Payroll/ProjectPay.cs`).

- **Period:** the week (following the company's week start), month or quarter containing `date` (today by default). Never a future period (`400 project_pay_period_in_future`).
- **Each work entry** is paid as Salaries pays it: its hours within schedule, plus any overtime that made up a shortfall in the month, at the person's hourly rate that day (their salary's rate of that month), and the rest of its overtime at the overtime rate × the multiplier. A salary paid past an overtime threshold that month has no premium on projects: all its hours are at the hourly rate (the threshold, above). Project cost prices labour the same way ([projects.md](projects.md)), so the two agree on every entry; Project pay leaves out the paid break.
- **Left out:** paid breaks and salary deductions. They aren't worked on any project, so project pay doesn't add up to Salaries. Project cost is different: it counts everyone's paid break as labour ([projects.md](projects.md)).
- Overtime and made-up hours are worked out from the person's whole day and month, whichever projects they worked on. A leaver's hours ledger ends on the day they left, as in Salaries.
- Grouped by project, then person and currency; projects are ordered by USD pay. Someone with no pay record is listed with `priced: false` and paid 0.

