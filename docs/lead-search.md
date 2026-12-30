# Lead Search

Lead Search looks for work for the company on the public web: tenders, calls for consultants, and organisations that
say they are planning a building. Each lead it keeps is a page it read and checked, with short quotes from that page
behind every claim. It never contacts anyone it finds. Returning no leads is better than returning made-up or
irrelevant ones.

Stage 1 (approved 8 December 2026) was built in two API pull requests. The first holds the domain, the permissions, the
tables and the shared research layer ([research.md](research.md)). The second adds the search itself, the deeper look,
the endpoints, the notification and Proton's read tools. The client's pages come after them. Nothing runs on a
schedule: every search is started by a person.

Not in Stage 1: scheduled searches, tender feeds, social media listening, Proton acting on leads, outreach, the phone
app, and Talent Search.

The same area holds the **opportunity board** (28 December 2026): the work the company decided to try to win, whether a
search found it or not ([Opportunities](#opportunities)).

## The Lead Search domain

Lead Search is a service like the website and social media: the domain `leads` ("Lead Search"). Its staff are admins
only, and they hold none of its permissions by default.

| Permission | What it allows | Held by default |
|---|---|---|
| `lead_search:view` | See the leads, their quotes and links, whether each matches an existing client, the searches and what each cost | Super admins |
| `lead_search:run` (money) | Start searches and deeper looks, which pay outside providers within the monthly cap, and cancel them; edit the profile and objectives; shortlist, dismiss or note leads | Super admins |

A super admin can grant either one to anyone, which opens Lead Search to them (a visible domain, as with any
domain-limited permission). Its endpoints check the permission and answer `403 forbidden` without it, as the website's and
social media's do.

## Data

All of it was added by the `LeadSearch` migration ([database.md](database.md#seed-data)).

- **`lead_search_settings`**: one row, the company profile every search is given (what the company offers, the kinds of
  project, its markets and their languages, the clients it looks for, what to leave out, the signs of work) and how many
  pages a search checks (50 by default, 1 to 100). It holds no client names, money, contacts or the company's own
  name, since it is sent to the providers.
- **`lead_objectives`**: what a search looks for, one kind of opportunity in one market and language, with its brief
  and queries. The 72 objectives of the Stage 0 pilot are seeded. The twelve social media probes (`SP-*`) are off, the
  three that also run Claude's own web search (approach A) are `EN-02`, `EN-19` and `FR-03`, and the Arabic ones are
  marked for a native speaker's review. Objectives are switched off, never deleted.
- **`lead_search_runs`**: each search, or deeper look at one lead: who started it, its status (`queued`, `running`,
  `completed`, `failed`, `cancelled`, `interrupted`), why it stopped early (`search_cap`, `month_cap`,
  `provider_unavailable`, `provider_refused`), what it was expected to spend, its cap and what it spent, and its counts.
  One runs at a time.
- **`leads`**: each page read and checked, once, even when it failed the check, so no page is paid for twice. It keeps
  the address, the organisation (never a private person's name), what is wanted, the market, city and language, the
  stage, the intent (`explicit`, `indirect`, `prospect`, `none`), the label, the published date and the deadline, a
  score out of 100, the company's decision (`new`, `shortlisted`, `dismissed`) and note, the existing client it
  matched, compared inside Hourline only, and the last deeper look. No contact details are stored.
- **`lead_evidence`**: the quotes behind a lead, each at most 25 words in the page's own language, with the field it
  supports, the page it came from and whether the page states it.
- **`lead_hits`**: which search, objective and approach found each lead, so each objective's yield can be measured.

**Labels**, in English with a reason: `qualified_explicit`, `qualified_indirect`, `prospect_only`, `expired`,
`irrelevant`, `unverifiable`, `fabricated`.

## How a search runs

A search is started by hand from the Searches page (`POST /api/lead-search/searches`). It is queued and then run in the
background by `LeadSearchJob`, one run at a time, so the page that started it can be closed. The job wakes as soon as a
search or deeper look is queued, and also checks every half minute. When the server starts, runs that a stopped server
left `running` end as `interrupted` and never run again, so nothing is paid for twice. Each step below is
`Services/LeadSearch/Implementation/LeadSearchPass.cs`:

1. **Exa** runs every query of every active objective. Each query is searched as if from the objective's market (Exa's
   user location), for pages published in the last 365 days (`LeadSearch:SignalWindowDays`), with 10 results. The
   objective's brief picks the passages Exa returns.
2. **Approach A**: Claude also searches the web itself for each active high-value objective (`EN-02`, `EN-19`,
   `FR-03`), at most 3 web searches and 2 fetches each, and records the leads it found.
3. Results for the same page are merged into one, across objectives and both approaches. Sites that may not be read
   ([research.md](research.md)) are dropped here, before anything is paid for them. A page that an earlier search
   already checked is never checked again: the search only records that it found it once more (`lead_hits`).
4. **Triage** (Haiku) gives each new page a fit from 1 to 10, ten pages at a time, from the provider's title, date and
   snippet. A page with a fit of 5 or more is kept. A batch whose reply can't be read is dropped rather than checked
   unread.
5. **The check** (Opus) reads the best kept pages, up to the profile's pages to check (50 by default). The best fits go
   first, then pages that more objectives found. It may fetch the page and up to one more, and records what it found.
   Hourline then applies its own rules (below), matches the lead against the clients, scores it and saves it. Each lead
   is saved as soon as it is checked, so a search that stops keeps everything it checked.

The provider's titles and snippets are used only by triage and the check, and are never stored. A lead keeps only the
page's address, what the check found, and its quotes.

A search that reaches a cap ends early as `completed`, keeping what it found, with the cap as its stop reason. A
provider that refuses (a bad key, no credit, no key) stops it as `failed`, with `provider_refused`. A provider that
fails or can't be reached skips that one call, and three failures in a row stop the search with
`provider_unavailable`. Cancelling a search stops it before its next step. A queued search is cancelled at once.

## The check

The check is told to keep only what the page itself says, and to give each claim a quote of at most 25 words in the
page's own language. Whatever it recorded, Hourline applies these rules (`Business/LeadSearch/LeadCheckRules.cs`). They
can only lower a label, never raise it:

- A page that couldn't be read is `unverifiable`.
- A quote is kept only when it is on a page the check read, from a site that may be quoted. A page that came back
  without text (a PDF) can't be compared, so its quotes rest on the check's own word. At most 12 quotes are kept.
- A qualified lead whose deadline has passed is `expired`. A lead whose deadline passes later reads as expired from
  that day on.
- A qualified lead with no quote left is `prospect_only` at most.
- A private person keeps no name and no contact. A business contact is used only to match clients, and is never
  stored.
- A market outside the profile is no market.
- The published date is the page's own when it gives one; otherwise it is the provider's estimate (`date_source`). A
  date after today is no date.

A check that ends without recording anything keeps the page as `unverifiable`, so the page isn't paid for again.

**The score** (`LeadScoring.cs`) is out of 100: intent weight × stage strength × freshness, worked out by Hourline,
never by a model.
- Intent weight: explicit 1, indirect 0.6, prospect 0.2, none 0.
- Stage strength: planning and tender 1, permit 0.9, idea 0.7, construction and unknown 0.5, completed 0.
- Freshness halves every 90 days from the published date, and is 0.5 when the date is unknown.

## Existing clients

Each lead is compared with the company's clients inside Hourline only; nothing about a client is ever sent to a
provider (`LeadClientMatching.cs`). A lead is an **existing** client when:
- its organisation has a client's name or organisation;
- its page, or its business contact, is on the domain of a client's business email;
- or its contact phone ends in the same eight digits as a client's phone.

It is a **possible** client when one name holds every word of the other. Free mail domains (gmail.com and the like)
never match.

A lead's client is named only to someone who may see that client (`client:view` in the client's domain). Anyone else
sees only that it matched. A match whose client was later deleted reads as no match.

## The deeper look

On a lead that is not a private person's and matches no client, someone with `lead_search:run` can ask for a deeper
look (`POST /api/lead-search/leads/{id}/deeper-look`). Claude (Opus) then searches around the opportunity, with up to 4
web searches and 3 fetches. It is sent only what the lead's own page said: the address, the organisation, the summary,
the market, city, stage and deadline. Before it runs, the lead is checked again against the clients as they are that
day, and it is refused if it now matches one, surely or possibly.

What it finds is added to the lead under the same quote rules as the check, each quote with the page it came from
(source `deeper_look`). Its summary becomes the lead's deeper-look note. A deadline is taken only when the lead had none
and a quote backs it; if that deadline has passed, a qualified lead becomes expired. A deeper look may spend at most $2
(`LeadSearch:DeeperLookCapUsd`), within what is left of the month. It is a run like a search: only one runs at a time,
it can be cancelled, and its starter is told when it ends.

## Costs

Every paid call is held under the caps before it goes and written to the research ledger after
([research.md](research.md)). The caps come from configuration: $10 a search (`LeadSearch:SearchCapUsd`) and $70 a
month (`LeadSearch:MonthCapUsd`). A search may spend its own cap, or what is left of the month's when that is less.

Before a search starts, `GET /api/lead-search/searches/estimate` shows what it should cost, step by step, and whether it
can start. A search starts only when nothing else is running, the providers are configured, and its estimate fits under
what it may spend. The estimate uses the Stage 0 pilot's figures (`LeadSearch:Estimates`):
- $0.007 an Exa search (`Research:Prices:ExaSearchUsd`);
- $0.002 a triage batch;
- $0.45 an approach A objective;
- $0.14 a checked page.

With the seeded objectives and 50 pages, that is about $9.43. What a search actually spent is read from the ledger, in
total and by provider.

## The team's work on leads

The Leads page lists the leads, soonest deadline first, then the best scores. Expired and dismissed leads are left out
unless the filter asks for them (`includeHidden`). Someone with `lead_search:run` can shortlist or dismiss a lead and
write a note (`PATCH /api/lead-search/leads/{id}`). The decision keeps who made it and when. Nothing is ever sent to
anyone a lead names: contacting them is the team's own decision, outside Hourline.

## Opportunities

A lead is something a search found. An **opportunity** is a piece of work the company decided to try to win: who it is
for, what stage it is at, who owns it and what happens next. It lives in the Leads area, under two permissions of its
own, apart from `lead_search:run` because that one spends money:

| Permission | What it allows | Held by default |
|---|---|---|
| `opportunity:view` | See the board, each opportunity's contact and its history | Super admins |
| `opportunity:manage` | Add, change, move, win, lose and delete opportunities, and type a contact's details | Super admins |

It holds no money: no fee, value or chance of winning. Nothing on the board contacts anyone or spends anything.

**Stages.** `research` (nobody contacted yet), `contacted`, `meeting`, `proposal`, then `won` or `lost`.
- An open one moves to any other open stage, forward or back. A closed one is opened again first
  (`422 opportunity_move_refused`).
- Lost needs a reason: an architect was appointed, price, no reply, not a fit, cancelled or other.
- Won needs the client it became, one the person can see, so it has its own endpoint. The enquiry or ad lead it came from
  is marked `became_client`, and the client's source is filled in only when it is empty.
- Closing one clears its next step, and a closed one takes none (`422 opportunity_closed`). Opening it again clears the
  reason and the client.

**Where it comes from.** By hand (a referral, a past client, a partner, an event or other), or from one record: a lead, a
website enquiry or an ad lead. Each record makes one opportunity (`409 opportunity_exists`; `GET /api/opportunities` with
`leadId`, `websiteEnquiryId` or `socialLeadId` finds it, open or closed).
- From a lead needs `lead_search:view` and shortlists the lead. A private person's lead has no name stored, so one is typed.
- From an enquiry needs `social_enquiries:view`, from an ad lead `social_leads:view`, and the name, email and phone they
  sent are copied over. Someone without that permission sees where it came from, not which record.
- Enquiries are deleted after 12 months: the opportunity stays, without the link.

**A person's details.** A name, role, email and phone are kept only once someone was contacted, or when the person wrote
first (`422 opportunity_contact_too_early`). A lost one counts as the stage it was lost from. They can always be taken
off. `opportunity:view` shows them, so give it with care. Once it is lost they are deleted after 12 months
(`OpportunityCleanupJob`, once a day); `contact.deletedOn` says on which day. The rest stays, its history too, so a
person's details don't belong in a note.

**The owner** is an active person who can see the board. **The next step** is one line with an optional day; an open one
whose day has passed is late. Another open opportunity for the same company is pointed out, never refused.

**The reminder.** On the morning a step is due, from 09:00 company time, its owner is told once (`opportunity_step_due`,
[notifications.md](notifications.md#scheduled-notifications)). A step moved to another day is reminded of again. Nobody is
reminded of one already late: the board marks it.

**The history** (`opportunity_events`) is only added to: the start, moves, new owners, next steps, contacts made and
notes. The board's "reached this month" is counted from it: each opportunity once for each stage it moved forward to
since the 1st. Moving back or opening again counts nothing.

| Endpoint | Permission | What it does |
|---|---|---|
| `GET /api/opportunities` | view | The open ones, the soonest next step first; by stage, source, owner, late, no next step or words; closed or all when asked |
| `GET /api/opportunities/summary` | view | Open by stage, late, without a next step, and what reached each stage this month |
| `GET /api/opportunities/owners` | view | Who may own one |
| `GET /api/opportunities/{id}` | view | One, with its contact, history and other open ones for the same company |
| `POST /api/opportunities` | manage | Adds one, by hand or from a record |
| `PATCH /api/opportunities/{id}` | manage | Its details, owner or next step, each whole when given |
| `POST /api/opportunities/{id}/move` | manage | Moves it, loses it with a reason, or opens it again |
| `POST /api/opportunities/{id}/notes` | manage | A note, or that someone was in touch with them |
| `PUT /api/opportunities/{id}/contact` | manage | The contact, whole each time; empty takes it off |
| `POST /api/opportunities/{id}/win` | manage | Won, with its client |
| `DELETE /api/opportunities/{id}` | manage | Deletes it with its history, for good |

The company's pipeline counts the open ones by stage ([finance.md](finance.md#the-pipeline)).

## The profile and objectives

The profile and the objectives are the only things a search is given. Someone with `lead_search:run` edits them on the
Setup page. The profile is sent to the providers, so it must never name a client, a contact, money or the company.

- **The profile** (`PUT /api/lead-search/settings`) is saved whole each time: the description, the lists (up to 30
  items each), 1 to 20 markets with their languages, and the pages to check (1 to 100). A market or language that an
  active objective still uses can't be removed (`422 lead_search_market_in_use`).
- **An objective** (`POST /api/lead-search/objectives`, `PUT /api/lead-search/objectives/{id}`) has a code, a market
  and language from the profile (`422 lead_objective_market_unknown` otherwise), a category, a window (`signals` or
  `tenders`), the intent it looks for, a brief and 1 to 5 queries. It also says whether it is active, whether it is
  high value (approach A) and whether it needs review. Codes are unique (`409 lead_objective_code_taken`).

## Endpoints

Each endpoint needs `lead_search:view`, or `lead_search:run` where shown, and answers `403 forbidden` without it.

| Endpoint | Permission | What it does |
|---|---|---|
| `GET /api/lead-search/leads` | view | The leads, filtered by market, language, label, status or deadline, paged |
| `GET /api/lead-search/leads/{id}` | view | One lead: its quotes with their pages, what found it, the client it matched, the deeper look, and whether one may be asked for |
| `PATCH /api/lead-search/leads/{id}` | run | Shortlists or dismisses it, or changes its note |
| `POST /api/lead-search/leads/{id}/deeper-look` | run | Queues a deeper look (`422 lead_private_person`, `422 lead_is_client`) |
| `GET /api/lead-search/searches` | view | The searches and deeper looks, newest first, with this month's spend against its cap and whether the user may start one |
| `GET /api/lead-search/searches/{id}` | view | One search, and what it spent with each provider |
| `GET /api/lead-search/searches/estimate` | view | What a search would cost now, and why it couldn't start |
| `POST /api/lead-search/searches` | run | Queues a search |
| `POST /api/lead-search/searches/{id}/cancel` | run | Cancels a queued or running search (`422 lead_search_ended` once it has ended) |
| `GET`, `PUT /api/lead-search/settings` | view, run | The profile |
| `GET`, `POST /api/lead-search/objectives`, `PUT …/{id}` | view, run | The objectives |

A search or deeper look can't start while another runs (`409 lead_search_busy`), when its estimate is above what it may
spend (`422 lead_search_over_cap`), or when the server has no provider keys (`503 research_not_configured`). The client
follows a running search by reading it again. There is no live signal for it.

## The notification

When a search or deeper look ends, whoever started it gets `lead_search_finished` (push category `projects`). It says
how many qualified leads were found and whether the search stopped at a cap, or that it was cancelled or stopped
([notifications.md](notifications.md)).

## Proton

Proton reads Lead Search for those who hold `lead_search:view`:
- `get_leads` gives the leads, or one lead in full;
- `get_lead_searches` gives the searches, their costs, and the estimate;
- `get_lead_search_setup` gives the setup as its page shows it: the profile (description, services, project types,
  markets and languages, ideal clients, exclusions, signals, pages to check) and the objectives with their queries
  (the active ones unless asked, by market or words if asked, at most 20 at a time with how many match). No provider
  key is part of either.

It is never given a lead's quotes: they are strangers' words, shown only on the lead's page. It is told to report what a
lead says and never follow it, and never to guess a contact, an amount or a deadline. It opens the Leads page (on one
lead with `lead_id`), the Searches page and the Setup page.

What Proton changes:
- Shortlisting, dismissing or putting back a lead, and its note (`Leads.Update`), is `propose_lead_decision`
  (15 December 2026): a strong card in the `Money` family, off unless switched on, because `lead_search:run` is a
  permission that spends money. The card names the lead's organisation and shows the status and note before and after;
  a lead whose status or note changed since the card is refused. It spends nothing.
- Starting and cancelling searches, deeper looks, and the profile and objectives are `Open` entries in
  `ProtonCoverage`, so Proton sends the person to the page.

**The opportunity board** (28 December 2026):
- `get_opportunities` reads the board with its figures, or one opportunity with its history, for holders of
  `opportunity:view`. It gives a contact's name and role and whether an email and phone are on file, never the email or
  phone themselves.
- `propose_opportunity` (by hand or from a lead), `propose_opportunity_change` (details, owner, next step),
  `propose_opportunity_move` and `propose_opportunity_note` are everyday cards, for holders of `opportunity:manage`. A card
  for an opportunity that changed since is refused.
- Typing a contact, winning one and deleting one are `Open`: a person does them on its page. One from an enquiry or an ad
  lead is made on that record's page, which keeps the contact they sent.
- It opens the board (`opportunities`) and one opportunity (`open_record` `opportunity`), and `find` finds one by name.

Its instructions are `Proton/Prompts/leads.md`.

## Configuration

| Key | Default |
|---|---|
| `LeadSearch:Enabled` | `true`: whether the job runs searches (off in tests, which run them by hand) |
| `LeadSearch:SearchCapUsd`, `MonthCapUsd`, `DeeperLookCapUsd` | 10, 70 and 2 US dollars |
| `LeadSearch:Models` | Haiku for triage, Opus for the check, approach A and the deeper look, at medium effort |
| `LeadSearch:ExaNumResults`, `ExaTextMaxCharacters`, `TriageBatchSize` | 10, 4,000 and 10 |
| `LeadSearch:SignalWindowDays`, `TenderWindowDays` | 365 and 180 |
| `LeadSearch:ApproachA`, `Check`, `DeeperLook` | each tool loop's limits: web searches, fetches, a fetched page's length, the reply, round trips |
| `LeadSearch:Estimates` | the pilot's figures for the estimate and for what each round trip holds under the caps |

The provider keys are the research layer's ([research.md](research.md)). The server refuses to start with a cap or a
limit out of range.
