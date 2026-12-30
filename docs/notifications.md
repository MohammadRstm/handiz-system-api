# Notifications

Everyone has a bell. A notification belongs to one person and stores structured data only: its kind, who did it, the project, the subject and a payload. The client writes the text and the link from those, so web and mobile render it the same way.

## Endpoints

All of them need only a signed-in user and act on the caller's own notifications.

| Method and path | Purpose |
|---|---|
| `GET /api/notifications?unreadOnly=&page=&pageSize=` | Newest first, 20 a page by default (1–100) |
| `GET /api/notifications/unread-count` | `{ unread }`, for the badge. Reload it on the live `notifications` signal (see [messaging.md](messaging.md#live-updates)) |
| `POST /api/notifications/{id}/read` | Marks one read and returns the unread count left |
| `POST /api/notifications/read-all` | Marks all read and returns `{ unread: 0 }` |

- Someone else's notification reads as `404`.
- A notification about a project of a domain the person can no longer see (they moved, or lost a cross-domain grant) is hidden from the list and the count, and reads as `404`.
- Each item has `kind`, `actor` (`id`, `name`), `project` (`id`, `title`, `domain`), `subjectType`, `subjectId`, `payload`, `count` (how many things a rolling digest sums up, otherwise 1), `createdAt` and `readAt`.

## Keeping notifications

A notification is kept for a week (`NotificationService.KeepFor`), read or not. `Jobs/NotificationCleanupJob` deletes older ones when the API starts and then daily; `NotificationScheduler:CleanupEnabled` switches it off, as the integration tests do. A rolling digest is dated by its latest update, so one still in use stays. A once-only notification is never sent again after it is deleted: an invoice that stays overdue is flagged once, not every week.

## Who receives one

Every notification goes through one sender (`INotificationSender`), which applies the same rules everywhere:

- never the person who did it;
- each person once;
- only active people who can see the notification's domain;
- no money in payloads, so a notification can't reveal amounts to someone who later loses `financial:view`. The page it links to checks permissions as usual.

Reading checks again. A notification sent because of what the reader could see (someone's hours, money, salaries) is only listed, counted and openable while they still hold that permission: `work_logged`, `work_digest` and `hours_missed_list` need `work_entry:view_all`, `hours_short` needs `salary:view`, and the money kinds need `financial:view` (`Business/Notifications/NotificationAccess.cs`). The salary advance kinds sent to those who give advances (`salary_advance_requested`, `salary_advance_withdrawn`, `salary_advance_unsettled`) need `salary_advance:manage`; the three sent to the person (`salary_advance_approved`, `salary_advance_declined`, `salary_advance_recorded`) need nothing. No salary advance notification carries an amount: [company.md](company.md#salary-advances). The time-off kinds sent to the super admins (`time_off_requested`, `time_off_undecided`, `time_off_withdrawn`, `time_off_ended`, `time_off_online`, `time_off_hours`) need `time_off:decide`. No time-off notification carries the reason, and only `time_off_approved` carries whether it is paid ([time-off.md](time-off.md)).

"Holders of a permission" means the active people who hold it and can see the domain, super admins and people granted it from the other domain included. "The domain's people" means the active admins and employees whose home domain it is; super admins are left out of these broadcasts.

Some notifications are **rolling digests**: one per person per digest key. Each repeat adds 1 to `count`, takes the newest payload and actor, and shows as new and unread again.

Project news (new projects, status changes, added requirements) follows the domain's `notifyProject` setting. Everything else always sends.

## Kinds

| Kind | Sent to | Subject | Payload |
|---|---|---|---|
| `requirement_assigned` | People newly assigned a requirement | the requirement | `text`, `deadline`, `projectTitle` |
| `work_logged` | Holders of `work_entry:view_all` in Design, per `notifyEntry` (see [design.md](design.md)) | the work entry | `authorName`, `projectTitle`, `minutes`, `description` |
| `work_digest` | The same, when `notifyEntry` is `digest`: one per person per day | — | `minutes`, `latestName`, `projectTitle` |
| `entry_comment` | The work entry's author | the work entry | `authorName`, `text`, `entryDescription` |
| `log_department_blocked` | The project's owner and every super admin, when someone logs hours on a project their department isn't on (see [projects.md](projects.md#departments)). Rolling per project and department (`log-department-{projectId}-{teamId}`) | the blocked change | `projectTitle`, `personName`, `departmentName`, `teamId` |
| `work_entry_released` | The person whose hours waited for their department, once it was added. Rolling per project and outcome | the project | `projectTitle`, `released`, `reason` (when not released) |
| `meeting_scheduled` | Holders of `meeting:manage`, when someone without it sets a project meeting; those of them it invites get `meeting_invited` instead | the meeting | `authorName`, `projectTitle`, `topic`, `startsAt`, `endsAt` |
| `meeting_invited` | A general meeting's attendees and a project meeting's invitees, when they are added (as it is set, or later) | the meeting (a project meeting's carries its project) | `authorName`, `projectTitle` (null for a general meeting), `topic`, `startsAt`, `endsAt` |
| `meeting_moved` | The same people, when its time changes | the meeting | the same |
| `meeting_cancelled` | The same people, when it is deleted or they are taken out | the meeting | the same |
| `materials_added` | Holders of `material:manage` | the project | `count`, `projectTitle` (someone recorded expenses on a site; the kind keeps its name, the text says "Expenses added") |
| `labour_week_submitted` | Holders of `labour_report:manage` | the project | `weekStart`, `updated`, `projectTitle` |
| `project_created` | The domain's people | the project | `projectTitle` |
| `project_status_changed` | The domain's people, on hold, resume, complete and reopen (not archive) | the project | `projectTitle`, `change` (`hold`, `resume`, `complete`, `reopen`) |
| `project_owner_set` | The new owner | the project | `projectTitle` |
| `project_nearly_done` | The owner and holders of `project:change_status`, each time an active project's progress crosses 90% | the project | `projectTitle`, `progressPct` |
| `requirements_added` | The domain's people other than the requirement's assignees. Rolling: one per project per day (`requirements-added-{projectId}-YYYY-MM-DD`) | the latest requirement | `projectTitle`, `latestText` |
| `requirement_done` | Its assignees and holders of `requirement:manage` | the requirement | `projectTitle`, `text` |
| `invitation_accepted` | Whoever sent the invitation, and holders of `employee:invite` in the new person's domain | the new person | `role`, `domain` |
| `role_changed` | The person, after a manual change or an automatic one from a permission change | the person | `from`, `to`, `domain`, `automatic` |
| `domain_changed` | The person moved | the person | `from`, `to` |
| `team_changed` | The person, when an admin changes their team | the person | `teamId` (null when taken out of a team) |
| `pay_changed` | The person | the person | `effectiveFrom` (never the amount) |
| `permissions_changed` | The person | the person | `granted`, `revoked`, `reset` (permission codes) |
| `hours_excused` | The person | the excuse | `month`, `kind`, `minutes`, `days`, `isPaid` |
| `schedule_changed` | The person | the person | `effectiveFrom`, `followsDefault` |
| `holiday_added` | Every active staff member (each domain's people and every super admin) but whoever added it; never clients ([company.md](company.md), "Company holidays"). Push: "Company holiday", "{name} is a company holiday on {day}." (or "from {first} to {last}") | the holiday (`holiday`) | `name`, `days`, `firstDay`, `lastDay` |
| `holiday_changed` | The same, when its name or days change. Push: "Holiday changed", "{name} is now on {day}." | the holiday | the same, as it now stands |
| `holiday_removed` | The same, when it is removed. Push: "Holiday removed", "{name} on {day} is no longer a company holiday." | the holiday (now gone) | the same, as it stood |
| `time_off_requested` | Holders of `time_off:decide` (every super admin) | the request | `name`, `firstDay`, `lastDay` (never the reason) |
| `time_off_withdrawn` | The same, when the employee takes back a pending request | the request | `name`, `firstDay`, `lastDay` |
| `time_off_approved` | The employee | the request | `firstDay`, `lastDay`, `isPaid` (with `time_off_changed`, the only places the paid flag is sent) |
| `time_off_declined` | The employee | the request | `firstDay`, `lastDay` |
| `time_off_rejected` | The employee, when approved time off is taken back | the request | `firstDay`, `lastDay`, `endedOn` |
| `time_off_changed` | The employee, when a super admin changes approved time off's days or pay | the request | `firstDay`, `lastDay`, `isPaid`, `previousFirstDay`, `previousLastDay`, `previousIsPaid`, `reason` (the super admin's reason for the change) |
| `time_off_back` | The person's department (active employees and admins) and every super admin, never the person, when time off already under way is rejected, or changed so the person is no longer off today | the person | `name`, `userId` |
| `time_off_ended` | Holders of `time_off:decide`, when someone leaves, moves out of Design or becomes an admin and had open time off | the person | `name`, `userId`, `why` |
| `time_off_online` | Holders of `time_off:decide`, when someone on time off uses the app. Once a day per request (`time-off-online-{requestId}-{yyyyMMdd}`) | the person | `name`, `userId`, `lastDay` |
| `time_off_hours` | Every super admin (listed for holders of `time_off:decide`), when someone logs hours on a day of their own time off, or on a company holiday they work: they wait for approval ([time-off.md](time-off.md), "Hours and time off"). Until 26 Nov 2026 it alerted, once an hour, that someone off tried to log hours (subject the person) | the blocked change (`blocked_change`) | `name`, `userId`, `day`, `holiday` (the company holiday's name when the day is one, otherwise null) |
| `time_off_hours_decided` | The person, when their hours on a day off are approved (as overtime or not) or turned down | the project | `projectTitle`, `day`, `approved`, `asOvertime`, `waiting` (approved but kept again by the profit floor or their department) |
| `salary_advance_requested` | Holders of `salary_advance:manage` who see the person's domain (every super admin for a super admin), never the person asking, when someone asks for a salary advance | the advance (`salary_advance`) | `name` (never the amount nor the reason) |
| `salary_advance_withdrawn` | The same, when the person takes back a pending request | the advance | `name` |
| `salary_advance_approved` | The person, when a super admin approves their request | the advance | none (`{}`) |
| `salary_advance_declined` | The person, when a super admin declines it | the advance | none (`{}`) |
| `salary_advance_recorded` | The person, when a super admin records an advance they handed over without a request | the advance | none (`{}`) |
| `salary_advance_unsettled` | Holders of `salary_advance:manage`, the person who deactivated them aside, when someone is deactivated with an advance still to pay back | the person (`user`) | `name`, `userId` |
| `client_added` | Holders of `client:manage` in the client's domain | the client | `name`, `organisation` |
| `invoice_issued` | Holders of `financial:view` | the invoice | `number` |
| `payment_recorded` | Holders of `financial:view` | the payment | `invoiceNumber`, `isInitial` |
| `pocket_requested` | Holders of `financial:view` who see Execution | the pocket money request | none |
| `pocket_round_off` | Holders of `financial:view` who see Execution, the mover too (it comes from the system), when a move into the pocket money leaves a site's profit off a whole thousand. One rolling notification per site: key `pocket-round-off:{siteId}`, unread again with each such move (see [execution.md](execution.md), "Pocket money") | the site | none |
| `change_blocked` | Holders of `financial:view` in the project's domain, the requester aside, when the profit floor refused a change (see [projects.md](projects.md), "Profit floor") | the blocked change | `projectTitle`, `kind` (never the amount) |
| `pay_change_held` | The super admins, when a pay change was held at the profit floor (see [projects.md](projects.md), "Profit floor"); read under `employee:pay_manage` | the blocked change | `personName`, `effectiveFrom`, `projectTitle` (the hardest hit), `projectCount` (never an amount) |
| `portal_client_message` | Staff taking part in a project's client portal discussion, when a client writes in its chat. Rolling per project (`portal_chat:{projectId}`) | — | `projectTitle`, `authorName` (never the text) |
| `portal_client_comment` | The project's manager and the file's uploader (everyone taking part on the staff side when neither does), when a client comments on a file. Rolling per file (`portal_comments:{itemId}`) | the item | `projectTitle`, `authorName`, `itemTitle` |
| `portal_mention` | Staff mentioned in a client portal message or comment, once each (`portal_mention:m{id}` / `c{id}`) | `message` or `comment` (subject id: the item, for comments) | `projectTitle`, `authorName`, `itemTitle` |
| `project_file_comment` | The file's uploader and everyone who commented on it before, never the author, when someone comments on a project file. Rolling per file (`file_comments:{itemId}`, counting again from 1 once read). Push: Messages, "File comment" | the item | `projectTitle`, `fileTitle`, `authorName` (never the text) |
| `social_post_submitted`, `social_post_approved`, `social_post_returned`, `social_post_published`, `social_post_failed`, `social_post_missed`, `social_connection_problem`, `social_posts_scheduled_by_proton`, `social_plan_done` | Social media's own: who gets each is in [social-media.md](social-media.md#notifications). Sent under the `social` domain, so only people who can see the area | the post (`social_post`); none for the connection | The start of the post's text, where it goes, its time; a note when it is sent back |
| `lead_search_finished` | Whoever started a Lead Search search or deeper look, when it ends: completed, stopped at a cap, cancelled, failed or interrupted ([lead-search.md](lead-search.md#the-notification)). Sent under the `leads` domain. Push: Projects, "Lead search done" with how many qualified leads were found, "Deeper look done", or that it was cancelled or stopped | the run (`lead_search_run`) | `kind` (`search` or `deeper_look`), `status`, `stopReason`, `qualified`, `leadId` (a deeper look's lead) |
| `proton_follow_up` | Only its owner, when something they asked Proton to keep track of falls due: once at its time, and for a promise or a wait again daily for a week while it stays open ([proton.md](proton.md#following-up-15-december-2026)). Push: Work, their own words as the body unless they hold a figure | `proton_commitment` | `kind`, `text` (null when it holds a figure), `again` |
| `proton_scheduled_change` | Only its owner, when a change they confirmed for a later time was carried out, or wasn't. Push: Work, never naming the change | `proton_action` | `title`, `status` (`done`, `failed`, `missed`), `message` |
| `talent_applications` | The job's owner, or holders of `talent:manage` for the general pool, when people apply through the careers page. One rolling notification per job (`talent_applications:{jobId}`, 0 for the general pool), counting again from 1 once read. Sent under the `talent` domain, read under `talent:view` ([talent.md](talent.md#notifications)) | the job (`job_position`); none for the general pool | `job` (its title, or null; never anything about who applied) |
| `project_closed` | Holders of `financial:view`, when a client project with revenue is finalised (completed, or archived without being completed). Each finalisation sends it: a project reopened and completed again reports its new margin | the project | `projectTitle`, `marginPct` (the final margin as a percentage, one decimal; never an amount) |
| `boq_submitted` | Holders of `project:pricing_manage` in Execution, and the site's owner, when an author submits an internal BOQ draft ([execution.md](execution.md#internal-drafts-private-and-submitted)) | the BOQ | `authorName`, `title` (never an amount) |
| `boq_draft_edited` | The draft's author, when someone else saves their submitted draft. Company-level, so an author who does not see Execution gets it. Rolling per draft (`boq-edited:{id}`), shown as new again after it was read | the BOQ | `editorName`, `title`, `projectId`, `projectTitle` |

## Scheduled notifications

Nobody's action sends these, so they have no actor. A background timer (`Jobs/NotificationScheduler`) runs every check when the API starts and then every `NotificationScheduler:IntervalMinutes` (60 by default), except the meeting reminders, which it runs every minute; `NotificationScheduler:Enabled` switches it off, as the integration tests do. Each check runs on its own, so one that fails is logged and retried on the next tick without stopping the others.

Every scheduled notification carries a key (`digest_key`) and goes to a person only once per key, however often the checks run. What was sent is remembered in `notification_sent_keys` (person and key), not by the notification, so it still holds after the notification is deleted (see [Keeping notifications](#keeping-notifications)). Its key stops a second API instance from sending it twice. Invoice, profit and portal-mention notifications that go once (`SendOnceAsync`) work the same way.

| Kind | When | Sent to | Subject | Payload |
|---|---|---|---|---|
| `weekly_summary` | From the first day of the week (the company's week start), for the week before, while Design's `weeklySummary` is on. Key `weekly-summary-{weekStart}` | Each Design employee holding `work_entry:create` (admins log no hours), zero hours included | — | `weekStart`, `minutes`, `entries`, `projects` |
| `project_idle` | An active Design project with no work for 7 days (counted from its start date when it has none), while Design's `notifyIdle` is on. Again after each new quiet stretch: key `project-idle-{projectId}-{quietSince}` | Its owner and holders of `project:change_status` | the project | `projectTitle`, `days`, `lastWorkOn` |
| `requirement_due_soon` | The day before an open requirement of an active project is due. Key `requirement-due-{id}-{deadline}` | Its assignees | the requirement | `projectTitle`, `text`, `deadline` |
| `requirement_overdue` | Once its deadline has passed, for deadlines up to 7 days ago (older ones are left alone, so turning this on doesn't flood anyone). Key `requirement-overdue-{id}-{deadline}` | Its assignees and holders of `requirement:manage` | the requirement | `projectTitle`, `text`, `deadline` |
| `invoice_overdue` | An issued invoice still unpaid after its due date. Key `invoice-overdue-{id}` | Holders of `financial:view` in its domain | the invoice | `number`, `dueOn` |
| `hours_short` | From the first of a month, when Design employees finished the month before flagged in the hours ledger. Key `hours-short-YYYY-MM` | Holders of `salary:view` | — | `month`, `count`, `people` (the 5 most short: `id`, `name`, `shortMinutes`) |
| `hours_missed` | The morning after a working day on which a Design employee logged less than the day required (every minute logged that day counts, overtime included). From 09:00 company time it judges yesterday, before that the day before. Days off, excused days (a day or whole-month excuse; a minutes excuse names no day) and days outside their employment never count (`Business/Payroll/MissedHours.cs`). It is only a reminder: the day can still be logged for the rest of the month. Key `hours-missed-{day}` | That employee (Design members holding `work_entry:create`) | — | `day`, `loggedMinutes`, `requiredMinutes` |
| `hours_missed_list` | With `hours_missed`: one list of everyone it went to that day. Key `hours-missed-list-{day}` | Holders of `work_entry:view_all` in Design (Design admins and super admins); never employees | — | `day`, `count`, `people` (all of them, by name: `id`, `name`, `loggedMinutes`, `requiredMinutes`) |
| `hours_reminder` | An admin asks someone who has logged no work this week to log their hours, from the Not logging page of the Design dashboard ([design.md](design.md#the-not-logging-page)). At most one a day per person, from anyone: the key `hours-reminder-{day}` is kept as a notification sent key, which stays after the notification is deleted | That employee (Design) | — | `senderName`, `weekStart`. Push: "Log your hours", "{sender} wants you to log your hours for this week now." (opens the work page) |
| `opportunity_step_due` | The day an open opportunity's next step is due, from 09:00 company time ([lead-search.md](lead-search.md#opportunities)). Once per day it is due: key `opportunity-step-{id}-{day}`. Never for one already late. Sent under the `leads` domain, read under `opportunity:view` | Its owner, while they can see the board | the opportunity | `name`, `organisation`, `step` (never the contact). Push: Projects, "Next step due", naming nothing |
| `time_off_expired` | A request still pending when its first day comes, which then becomes `expired`. Key `time-off-expired-{requestId}` | The employee | the request | `firstDay`, `lastDay` |
| `time_off_undecided` | A request starting tomorrow is still pending, from 09:00 company time the day before. Key `time-off-undecided-{requestId}` | Holders of `time_off:decide` | the request | `name`, `firstDay`, `lastDay` |
| `time_off_starts` | The first day of approved time off, from the first run that day (00:00 company time on). Not sent once it is rejected or over. Key `time-off-starts-{requestId}` | The person's department (active employees and admins) and every super admin, never the person | the person | `name`, `userId`, `lastDay` (never the reason or the paid flag) |
| `profit_low` | An active client project held to the profit floor is at 10% of its agreed amount or less. Sent by the change that took it there, or by the hourly check when nobody's change did. Once per project: key `profit-low-{projectId}` | Holders of `financial:view` in its domain | the project | `projectTitle`, `marginPct` (whole percentage, never an amount) |
| `profit_at_zero` | The same project is at zero profit or below: a forced change, or a change nobody made. Once per project: key `profit-zero-{projectId}` | Holders of `financial:view` in its domain | the project | `projectTitle`, `marginPct` |
| `project_cost_high` | No longer sent (`profit_low` replaced it, 29 Oct 2026); the ones sent before still read. Was: a Design client project's cost past 85% of its payment | Holders of `financial:view` in its domain | the project | `projectTitle`, `usedPct` |
| `invoice_draft_waiting` | A draft invoice still unissued 3 days after it was created. Key `invoice-draft-{id}` | Holders of `financial:view` in its domain | the invoice | `projectTitle`, `createdOn` |
| `invoice_sent_automatically` | A scheduled invoice went out on its day ([billing.md](billing.md), "Auto invoice"). Each one, no key | Whoever scheduled it | the invoice | `number`, `to` (null when what was on account paid it, so it wasn't emailed) |
| `invoice_send_due` | A scheduled invoice with no address to email reached its day, so it isn't issued. Key `invoice-send-due:{id}:{sendOn}` | Whoever scheduled it, to send it themselves | the invoice | `sendOn` |
| `invoice_send_failed` | A scheduled invoice's email failed; it is tried again on every run. Key `invoice-send-failed:{id}:{sendOn}` | Whoever scheduled it | the invoice | `sendTo` |
| `invoice_reminder_due` | An overdue invoice is due a reminder, but there is no address to email it to. Key `invoice-reminder-due:{id}` | Holders of `invoice:send` in its domain, to chase it themselves | the invoice | `number` |
| `meeting_soon` | A meeting starts within 10 minutes (`MeetingRules.ReminderMinutes`), checked every minute. A meeting set less than 10 minutes ahead is reminded at once (within a minute, next to its invitation); none is sent once it has started. Key `meeting-soon-{id}-{startsAt}` (`yyyyMMddHHmm`), so a moved meeting is reminded again, and someone invited after the reminder went out still gets it. A notification and its push, so mutes and quiet hours apply as to the other meeting kinds (`Services/Meetings/Implementation/MeetingReminders.cs`) | A project meeting's invitees and a general meeting's attendees, never whoever set it | the meeting (a project meeting's carries its project) | `projectTitle`, `topic`, `startsAt`, `endsAt`, `startTime` (`HH:mm` company time, for the push) |

The same timer also runs the domains' auto-archive (see [projects.md](projects.md), "Status"). Percentages (`usedPct`, `marginPct`) are money information, so they only go to holders of `financial:view`, and no notification carries an amount (N5).

A new deadline gets a new key, so moving a requirement's deadline warns again. Paying an invoice stops it being overdue; one that becomes overdue again later isn't flagged twice.

## Pushes

The phone app gets pushes for every notification and every chat message, and two reminders of its own. So does the website, in a browser or installed on a phone, once the person turns notifications on for that device ([Browsers](#browsers-web-push)). The bell and the in-app list are unchanged.

### How a push goes out

1. **Staged.** `NotificationSender` (all three send methods), the work digest of `WorkLogNotifier`, and `MessagingService` (team, direct and task-comment messages) stage pushes in `IPushQueue`, next to the live signals.
2. **Queued once committed.** `LiveUpdatesMiddleware` hands a request's pushes to an in-process queue only once it has succeeded; a failed request queues none. The scheduled checks and the invoice jobs queue theirs after their work.
3. **Checked again and sent.** `Jobs/PushDispatcher` decides everything at send time (`Services/Push/Implementation/PushDelivery`):
   - only phones and browsers whose session still has a valid refresh token receive anything (devices are tied to their session, see [me.md](me.md#my-devices));
   - a deactivated person gets nothing;
   - a notification goes out only while its reader may still read it: the same check as the list (the domains they see and `NotificationAccess`), so someone who lost `financial:view` gets no money pushes. One already read isn't pushed;
   - a muted category sends nothing; during quiet hours the push arrives silently.
4. **Provider.** `PushRouter` sends each push through its device's service. `ExpoPushProvider` sends the phone app's through Expo's push service, 100 messages a request; every 15 minutes `Jobs/PushReceiptsJob` checks the receipts, and a device Expo reports as `DeviceNotRegistered` (at sending or in its receipt) is deleted. `WebPushProvider` sends the browsers' ([Browsers](#browsers-web-push)).

Queued pushes live in memory: one queued when the API stops is lost, but the notification row and the in-app list are not. One API instance, as for the live connection.

### What a push carries

| Part | Content |
|---|---|
| Title and body | Short text written by the server (`Business/Push/PushText.cs`). Other kinds may name the project and who acted ("Rana assigned you a requirement on Villa Haddad"). Messages show the sender and the first 100 characters |
| Money kinds | A fixed neutral text, never a client's name, an amount, a margin, a cost or pay, nor the project's title: "Payment recorded. Open ID InDetails to see it.", "An invoice needs your attention.", "An invoice couldn't be sent automatically.", "Billing update. Open ID InDetails to see it.", "A project's money needs a look.", "A new client was added.", "Pay and hours update." (also the text of `pay_changed`, `hours_short` and every `salary_advance_*` kind) |
| `data` | Ids only: `{ forUserId, kind, notificationId?, target }`. `kind` is a notification kind, `message`, `log_reminder` or `labour_week_reminder`. `target` is the screen to open (`Business/Push/PushTarget.cs`): a project (with `section`), a requirement, a work entry, a chat (`teamId` or the sender's `userId`; the page `announcements` for Announcements, whose pushes are titled "Announcements" and name the sender before the preview), a labour week, a person, a client, an invoice, a payment, or a page (`notifications`, `work`, ...) |
| `badge` | Unread notifications (as the bell counts them) plus unread messages |
| `channelId` | The Android channel: the category below, `reminders` for the log reminder, `quiet` during quiet hours |

A rolling digest (`work_digest`, `requirements_added`) pushes in full at most once an hour per person; the updates in between only refresh the badge (no text, no sound). Browsers don't get those updates, since a browser shows every push it gets.

### Categories, mutes and quiet hours

| Category | Kinds |
|---|---|
| `work` | `work_logged`, `work_digest`, `entry_comment`, `log_department_blocked`, `work_entry_released`, `weekly_summary`, `hours_excused`, `schedule_changed`, `hours_missed`, `hours_missed_list`, `hours_reminder`, `holiday_added`, `holiday_changed`, `holiday_removed`, `proton_follow_up`, `proton_scheduled_change` |
| `requirements` | `requirement_assigned`, `requirements_added`, `requirement_done`, `requirement_due_soon`, `requirement_overdue` |
| `projects` | `project_created`, `project_status_changed`, `project_owner_set`, `project_nearly_done`, `project_idle`, `lead_search_finished` |
| `meetings` | `meeting_scheduled`, `meeting_invited`, `meeting_moved`, `meeting_cancelled`, `meeting_soon` |
| `sites` | `materials_added`, `labour_week_submitted`, `labour_week_reminder`, `boq_submitted`, `boq_draft_edited` |
| `money` | the `invoice_*` kinds, `payment_recorded`, `pocket_requested`, `pocket_round_off`, `change_blocked`, `pay_change_held`, `profit_low`, `profit_at_zero`, `project_closed`, `project_cost_high`, `client_added`, `pay_changed`, `hours_short`, and the six `salary_advance_*` kinds (`requested`, `withdrawn`, `approved`, `declined`, `recorded`, `unsettled`) |
| `people` | `invitation_accepted`, `role_changed`, `domain_changed`, `team_changed`, `permissions_changed`, and the fourteen `time_off_*` kinds (`requested`, `withdrawn`, `approved`, `declined`, `rejected`, `changed`, `expired`, `undecided`, `starts`, `back`, `ended`, `online`, `hours`, `hours_decided`), and `talent_applications` |
| `messages` | `message` (mentions and direct messages included), the client portal's `portal_client_message`, `portal_client_comment` and `portal_mention`, and `project_file_comment` |
| `social` | the six `social_post_*` kinds (`submitted`, `approved`, `returned`, `published`, `failed`, `missed`) , `social_connection_problem`, `social_posts_scheduled_by_proton` and `social_plan_done`. The phone app has no `social` channel yet, so these go on the `reminders` channel ([social-media.md](social-media.md#notifications)) |

`log_reminder` has no category, so it can't be muted. Each person chooses their own quiet hours and muted categories ([me.md](me.md#my-notification-settings)); until they do, quiet hours are 22:00 to 07:00 in the company's time zone and nothing is muted. A push during quiet hours is still delivered, without sound, on the `quiet` channel (passive on iOS); nothing waits on the server.

### Browsers (Web Push)

The website gets the phone app's pushes, with the same text, data and checks, through the browser's own push service: Google's (Chrome, most Android browsers), Apple's (Safari, and the app installed on an iPhone, iOS 16.4 or later), Mozilla's (Firefox) or Microsoft's (Edge). It is meant to replace the phone app.

- **Turning it on.** The person turns on "Notifications on this device" in their notification settings; the browser asks permission and subscribes with the server's public key (`GET /api/auth/web-push`, null while browsers get no pushes). The app registers the subscription with `PUT /api/auth/web-push` and stops it with `DELETE /api/auth/web-push`. On an iPhone this only works in the installed app.
- **Its session.** These endpoints sit under `/api/auth` because the refresh cookie, sent only there, names the browser's session: the subscription is a device of that session, the caller's own and still live, and its pushes end with it, as a phone's do. Signing out deletes it. The installed app's sessions last 30 days since last use ([authentication.md](authentication.md#the-installed-app)), so its pushes keep coming while it isn't opened.
- **One subscription, one device.** Its push token is the endpoint's SHA-256 (`Business/Push/WebPushEndpoints.cs`); a subscription registered by someone else moves to the caller, as an Expo token does.
- **Only push services.** The API posts to the address the browser registered, so it accepts only the four push services' hosts over HTTPS (`WebPushEndpoints.IsAllowed`), checks again when sending, and never follows a redirect.
- **Sending.** `WebPushProvider` encrypts each push to its browser (RFC 8291, `aes128gcm`, so the push service can't read it) and signs for it with the server's VAPID key (RFC 8292), both with .NET's own cryptography (`WebPushCrypto`). The push service keeps a push for an offline browser for a day (`TTL`); quiet pushes are sent with normal urgency and marked quiet, so the app shows them without sound where the browser allows it (Safari doesn't). A `404` or `410` means the browser unsubscribed: the device is deleted. There are no receipts.
- **What the browser gets.** `{ title, body, data, badge, quiet }`, where `data` is the phone's. The client's service worker (`src/sw.ts`) shows it and, when tapped, opens the page `data.target` names.

### Reminders

Push only: no notification row, so the website's bell is unchanged. The notification scheduler checks them every hour; each goes to a person at most once a day, remembered in memory (a restart can repeat one). The meeting reminder (`meeting_soon`) is a notification instead, with a key that survives restarts ([Scheduled notifications](#scheduled-notifications)).

| Kind | When | To |
|---|---|---|
| `log_reminder` | In the last hour of the person's working day (their own schedule or the company week), when what they logged within their hours is less than the day requires. Not on a day off or an excused day. While Design's `logReminder` is on | Design people who log hours (`work_entry:create`) |
| `labour_week_reminder` | Saturday from 15:00 company time, one per site whose current week isn't reported | Execution people with `labour_report:create`, for each active site they added an expense or submitted a week on in the last 4 weeks |

The timing rules are in `Business/Push/ReminderRules.cs`.

### Configuration

| Setting | Default | Notes |
|---|---|---|
| `Push:Enabled` | `false` | Nothing is queued or sent while off. `PUSH_ENABLED` in the server's `.env` |
| `Push:Expo:AccessToken` | empty | **Secret.** Expo's access token ("enhanced push security"). User secrets locally, `EXPO_ACCESS_TOKEN` in the server's `.env`. Without it, pushes are sent unauthenticated |
| `Push:WebPush:PublicKey` | empty | The VAPID public key (base64url) browsers subscribe with. `WEB_PUSH_PUBLIC_KEY` in the server's `.env` |
| `Push:WebPush:PrivateKey` | empty | **Secret.** The VAPID private key (base64url). User secrets locally, `WEB_PUSH_PRIVATE_KEY` in the server's `.env`. Browsers get no pushes, and aren't offered them, until both keys are set; the API won't start with half a pair or two halves that don't match |
| `Push:DeviceCleanupEnabled` | `true` | The daily removal of devices whose session ended. Integration tests switch it off |

The VAPID key pair is made once, for example with `npx web-push generate-vapid-keys`, and then never changed: push services tie every subscription to the public key, so a new pair means everyone turns their notifications on again. The `sub` of the VAPID signature is `Frontend:BaseUrl`, the site's address.
