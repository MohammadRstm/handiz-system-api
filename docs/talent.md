# Talent

The company's job openings and the people who apply for them: through the careers page of the public website, or added
by hand. It is the app's **Talent** area. This page covers what the API does today. The AI reading of a CV against a
job's requirements comes later ([Not built yet](#not-built-yet)).

Code:
- `Controllers/TalentController.cs`, and the careers endpoints on `Controllers/PublicWebsiteController.cs`;
- `Services/Talent/`: the jobs (`TalentJobService`), the people who applied (`TalentApplicationService`), the careers
  page (`PublicCareersService`), the CV store (`TalentCvStore`), filing an application under its person (`TalentIntake`),
  the notification (`TalentNotifier`) and the upkeep (`TalentMaintenance`);
- `Business/Talent/TalentRules.cs`;
- `Repositories/Talent/`;
- `Jobs/TalentCleanupJob.cs`;
- `Services/Email/Implementation/TalentEmails.cs`;
- the tables `job_positions`, `job_requirements`, `applicants` and `job_applications`;
- Proton's part: `Proton/Tools/TalentTools.cs`.

## Who

| Permission | Lets you |
|---|---|
| `talent:view` | See the Talent area: the jobs, the people who applied and their CVs |
| `talent:manage` | Write, open, close and delete jobs; move applications on, add people, delete them |

Both are limited to the `talent` domain. Super admins hold both.

## The Talent domain

Talent is a **service** like the website and social media (`DomainCodes.Talent`, in `DomainCodes.Services`): it has no
projects, clients or money.
- **Its staff** are admins whose home domain is `talent`, and they hold `talent:view` and `talent:manage` by default.
  It has no employees: inviting one is refused with `403 invitation_not_allowed` ("Talent staff are admins.").
- **They don't hold `proton:use` by default** (only social media's staff do, `PermissionCatalog.ServiceStaffHold`); a
  super admin can give it.
- **Anyone else** reaches the area once given one of its permissions, as with any domain
  ([authorization.md](authorization.md)).

## Jobs

A job is written as a **draft**, **opened** onto the careers page, and **closed** by hand or after its closing day.

| Field | Rule |
|---|---|
| `title` | 1 to 120 characters, with a letter or a digit |
| `city`, `country` | Required, up to 100 characters each. The country must be one of the place list's (a name or a code such as `LB`); it is kept by its name. The job form picks both from the website's place lists (`GET /api/website/places/...`), which `talent:view` and `talent:manage` read too |
| `workplace` | `on_site`, `hybrid` or `remote` |
| `contractType` | `full_time`, `part_time`, `contract` or `internship` |
| `description` | 20 to 8,000 characters, plain text |
| `payMin`, `payMax`, `payCurrency` | Optional. Either or both, 0 to 100,000,000, the maximum at least the minimum, with a three-letter currency |
| `payShown` | Whether the careers page shows the pay. Only with a pay |
| `portfolio` | `not_asked`, `optional` or `required`: whether the form asks for a link to a portfolio |
| `closesOn` | Optional: the last day applications are taken |
| `ownerId` | Who is hiring for it: they are told when people apply. The person who writes it by default, and always someone who sees the Talent area (`400 validation_failed` otherwise) |
| `requirements` | Up to 30, in order, each 3 to 300 characters on one line, and each a **must-have** or a nice-to-have |

**Fair requirements.** The title and every requirement are refused with `422 job_requirement_unfair` when they ask
about who someone is rather than what they can do: age, gender, marital status, religion, nationality as a condition,
appearance, a photo, a disability or a pregnancy (`TalentRules.ProtectedTrait`). The message names the words and
suggests asking for the right to work in the country instead of a nationality. It is a list of words, a guard rather
than a guarantee, and the description isn't checked: whoever writes it keeps it fair.

**Opening.** A job opens with at least one must-have and a closing day that is today or later, otherwise
`422 job_not_ready`. A closed job can be opened again. Opening or closing a job already so changes nothing.

**Its address.** The careers page's address of a job (`slug`) comes from its title, made unique with `-2`, `-3`, … It
follows the title while the job is a draft and stays the same once the job has been opened, so links already shared
keep working.

**Its revision** starts at 1 and goes up whenever the title, the description or the requirements change. The AI
reading of a CV will say which revision it read.

**Closing.** A job takes applications up to and including its closing day. From the next day the careers page no longer
shows it and its form is refused, and `TalentCleanupJob` closes it within six hours, dated the start of that day. A job
without a closing day stays open until someone closes it.

**Deleting** is only for a job nobody applied to; one with applications is closed instead (`422 job_has_applications`).

## The people who applied

**One person, many applications.** People are known by their email, whatever its case or spaces: applying again with
the same address updates their name, and their phone, city and country when given. Each of their applications is for
one job, or for the **general pool**: working with the company, with no job in mind. A person has at most one
application per job and one in the general pool.

**Applying again** for the same job (or the general pool) replaces that application's CV and answers and dates it
again; the old CV is deleted. Its status stays, except that an application they withdrew is new again. One address
can send at most 10 applications in 24 hours (`422 application_limit`).

**The CV** is a PDF, a Word file (`.docx`), or a JPEG or PNG picture of one, up to 10 MB. What it is comes from its first
bytes, never its name or the type the browser claims (`422 file_type_not_allowed`, `422 file_too_large`). It is kept
in the content store (R2 in production, [content-storage.md](content-storage.md)) under a random key
(`talent/cv/{random}`); its file name is kept only to name a download. A link to read it
(`GET /api/talent/applications/{id}/cv`) lasts five minutes: a PDF or a picture opens in the browser, a Word file
downloads.

**Statuses:** `new`, `shortlisted`, `interview`, `offer`, `hired`, `not_selected` and `withdrew`. Only a person
moves an application on: nothing in the API rejects, ranks or moves anyone by itself.

**Telling someone they weren't selected.** Setting `not_selected` with `tellApplicant: true` emails the person a short,
kind note (and, when they agreed to it, that their CV is kept for other roles for 12 months). It goes once per
application (`422 applicant_not_told` for a second time, or with any other status). It is sent before anything is
saved: if it can't go (`503 email_delivery_failed`), nothing changes and it can be tried again.

**Notes** are for staff only, up to 4,000 characters.

**Putting someone forward for another job** (`POST /api/talent/applications/{id}/consider`) makes them an application
for that job with a copy of the same CV and the same answers and agreement, marked as added by staff.
`409 application_exists` when they already have one there.

**Adding someone by hand** (`POST /api/talent/applications`, multipart) is for a CV that came another way: `jobId`
(none for the general pool), `name`, `email`, `phone`, `city`, `country`, `heardFrom` and the file in `cv`. Its
source is `staff`, and the person gets no email. `409 application_exists` as above.

**Deleting a person** (`DELETE /api/talent/applicants/{applicantId}`) deletes them, every application and every CV,
for good: when they ask, or by mistake. The CVs go first; if the store can't delete them, nothing is removed.

## How long people are kept

- **While any of their applications is for a job still open** (or a draft), they are kept.
- **Otherwise**, each application is kept six months from the day its job closed (from the day it was sent, for the
  general pool), or 12 months when the person agreed to be kept for other roles (`keepForFuture`). A person is kept
  as long as their longest-kept application.
- **`TalentCleanupJob`** deletes people past that day with their CVs, every six hours (the first an hour after
  start-up). A person whose CVs can't be deleted is kept and tried again.
- **`deleteAfter`** on an application is that day, or null while they are kept. It is worked out each time from the
  jobs, never stored.

## The careers page (no sign-in)

Under `/api/public/website`, with the website's other public endpoints ([website.md](website.md#public-api-no-sign-in)).
Only jobs taking applications are shown, and only what a candidate should see: never who is hiring, a pay that isn't
shown, or how many applied.

| Endpoint | Answer |
|---|---|
| `GET /careers` | `{ jobs: [summary] }`, newest first |
| `GET /careers/{slug}` | `{ summary, description, mustHave: [text], niceToHave: [text], portfolio }`, or `404` once the job no longer takes applications |
| `POST /careers/applications` | multipart/form-data, below. `202` once kept |

A summary is `{ slug, title, city, country, countryCode, workplace, contractType, pay, closesOn, openedAt }`, where
`pay` is `{ min, max, currency }` (either end may be null) or null when it isn't shown. Answers may be cached for a
minute.

**For search engines** the careers page and each open job are also served whole to crawlers, a job with its
`JobPosting` data for Google's job search; a closed job is a `404` there, and leaves the sitemap
([website.md](website.md#search-engines)).

**The form:**

| Field | Rule |
|---|---|
| `job` | The job's slug, or nothing for a general application. A job no longer open is `422 job_closed` |
| `name` | Required, up to 120 characters, no line breaks |
| `email` | Required, one plain address |
| `phone` | Optional, as on the contact form |
| `city`, `country` | Optional, up to 100 characters |
| `earliestStart` | Optional date |
| `expectedPay`, `expectedPayCurrency` | Optional, together |
| `rightToWork` | `yes` or `needs_visa`: required for a job ("can you work in its country?") |
| `portfolioUrl` | An http(s) link up to 500 characters. Required when the job asks for one; dropped when it doesn't ask |
| `heardFrom` | Optional, up to 100 characters |
| `source` | Optional tag from the page's address (`?source=linkedin`): lowercase letters, digits, `-` and `_` |
| `consent` | Must be `true`: they agree to the privacy notice |
| `privacyNoticeVersion` | Required: which notice they agreed to, kept with the application |
| `keepForFuture` | Whether they agree to be kept for other roles for 12 months |
| `website` | Never shown to visitors. Anything in it means a robot filled the form: the answer is still `202`, and nothing is kept or sent |
| `cv` | The file, as above |

- **Validation errors** come back as `400 validation_failed`, keyed by field.
- **The receipt.** Once kept, the person is emailed that it arrived. It is a courtesy: if it can't go, the application
  is kept and the failure logged. Replying reaches the company's contact email when one is set.
- **Rate limits.** 20 applications an hour per IP address (`RateLimiting:CareersApplicationPermitsPerHour`), failed ones
  included, on top of the public endpoints' 600 a minute. Requests are at most 11 MB.

## Staff endpoints

Under `/api/talent`. Reading needs `talent:view` or `talent:manage`; changing needs `talent:manage`.

| Endpoint | What it does |
|---|---|
| `GET /jobs` | Every job, newest first, with how many applied and how many are new; the general pool's counts; `canManage` |
| `GET /jobs/{id}` | One job with its description, pay, requirements and revision |
| `POST /jobs` | A new job, as a draft (`201`) |
| `PUT /jobs/{id}` | The whole job, requirements included. An open job's closing day can't move into the past |
| `POST /jobs/{id}/open`, `POST /jobs/{id}/close` | See [Jobs](#jobs) |
| `DELETE /jobs/{id}` | Only a job nobody applied to (`204`) |
| `GET /applications?jobId=&status=` | One job's applications, or the general pool's without `jobId`, newest first |
| `GET /applications/{id}` | One application, its person, their other applications and `deleteAfter` |
| `PUT /applications/{id}/status` | `{ status, tellApplicant }` |
| `PUT /applications/{id}/note` | `{ note }` |
| `POST /applications` | Someone added by hand (multipart, `201`), with the upload rate limit |
| `POST /applications/{id}/consider` | `{ jobId }` (`201`) |
| `GET /applications/{id}/cv` | `{ url, expiresAt }` |
| `DELETE /applicants/{applicantId}` | The person, for good (`204`) |

## Notifications

`talent_applications` tells whoever hires for a job that people applied: one rolling notification per job, counting
what came in until it is read. It goes to the job's owner, or, for the general pool, to whoever holds
`talent:manage`. Its payload is `{ job }` (the job's title, or null for the general pool), never anything about the
people who applied. It is sent under the `talent` domain and read under `talent:view`, and its push is in the `people`
category ([notifications.md](notifications.md)).

## Proton

- **`get_job_openings`** reads the jobs (title, place, status, whether they take applications, closing day, who is
  hiring) and how many applied to each, and to the general pool. It doesn't list who applied or read a CV.
- **`get_job_opening`** reads one job in full: its place, workplace and contract, its whole description, its
  requirements in order, the portfolio rule, closing day, status, who is hiring and how many applied. Never who applied,
  and never the pay range.
- **`open_page`** opens `talent_jobs` and `talent_applicants` for people who see the Talent area.
- **Opening who applied** (16 December 2026, the owner's decision: their details are already online). For people who
  see the Talent area (`talent:view` or `talent:manage`), `find` finds an applicant by the name the user says and names
  them, `open_record` `talent_application` opens their application on the Applicants page, and `open_surface`
  `talent_cv` opens their CV itself in its window (a Word file shows its download button; nothing downloads on its own).
  Each is read through the application's own GET for the user, so someone without the Talent area finds no one. Proton
  still never reads what a CV says, ranks or judges anyone, moves an application on, rejects or emails an applicant,
  or searches online for a person.
- **Job openings are cards** (15 December 2026), for holders of `talent:manage`: `propose_job` writes a job (a draft),
  changes it, opens it onto the careers page or closes it, in the `Website` family, since the careers page is the public
  website's; `propose_delete_job` deletes one nobody applied to, in `Deletes`. The card shows the description and
  requirements whole, and checks fairness, the country and the closing day before anything is saved. **A job's pay range
  never reaches Proton**: it isn't read, shown or kept with the card, a job Proton writes has none, and a change keeps the
  job's own, read again when it is confirmed. Who is hiring is kept too (the person confirming, for a new job). Both stay
  on the job's page.
- **Every other Talent write is `Open`**: hiring decisions and anything about a person who applied stay with a person on
  the page. Proton never moves, rejects or emails an applicant. The careers form is `Elsewhere`: a visitor's, without
  signing in.
- The prompt's navigation part (`Proton/Prompts/navigation.md`) tells it never to rank, judge or suggest moving on
  someone who applied.

## Not built yet

- **The AI reading of a CV** ("Analyze" next to a person, and its recommendation as a column): it will read the job's
  description and requirements (at a given revision) and the CV, say how the CV meets each must-have with the
  passages it relied on, and never decide, reject or rank on its own. It comes after the Lead Search service's
  shared foundation.
- **The Hourline pages** (the client) and **the website's careers page** are their own changes in those repositories.
- **The privacy notice** the form links to is the website's to write; the API keeps which version each person agreed to.
