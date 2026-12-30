# The Handiz system and ID InDetails

This repository is **the Handiz system**: the demo app that shows what the company can build, on
`https://system.handiz.org`. It started on 14 Dec 2026 as a fork of
[ID-Indetails-api](https://github.com/MohammadRstm/ID-Indetails-api) with its whole history, and its client is
[handiz-system-client](https://github.com/MohammadRstm/handiz-system-client) (forked from ID-Indetails-client the same
day). Because the history is shared, changes can move between the two systems in either direction.

- **ID InDetails** keeps running on its own server from its own repositories; nothing here deploys there.
- **The Handiz system** deploys to the demo server only (**Actions → Deploy**, `docs/demo-server-setup.md`).
- Changes made here stay here unless they are sent to ID on purpose, and ID's changes arrive only when merged in.

## Taking ID's changes (ID → Handiz)

In a local checkout whose `upstream` remote is ID (`git remote add upstream https://github.com/MohammadRstm/ID-Indetails-api.git`):

```bash
git fetch upstream
git checkout -b MR-Merge-ID-<date> origin/master
git merge upstream/master          # resolve conflicts, keeping the Handiz system's own changes
git push -u origin MR-Merge-ID-<date>
```

Open a PR to `master`, let CI pass, merge, then run **Deploy**. The client is the same with `main` and
ID-Indetails-client. Only changes made since the last merge come in.

- **Migrations:** when both sides added migrations, the EF model snapshot (`IdIndetailsDbContextModelSnapshot.cs`) is
  where they meet: keep both sides' entities. CI's "migrations apply" step checks the result.
- **The workflows and image names** here are the Handiz system's own (`handiz-system-*` images, deploy to the demo
  only, no load tests or Dependabot). Keep them when ID changes the same files.
- **Left out on purpose: supplier orders** (23 Dec 2026). ID's supplier orders came in with the merge and were taken
  back out with `git revert -m 1` of ID's merges (API PRs 334, 336 and 337; client PRs 346, 347, 349 and 350), so later
  merges don't bring them back. If ID changes them again, the merge may conflict there: keep them out, and never let
  the `SupplierOrders` migration in.

## Sending a change to ID (Handiz → ID)

In an ID checkout: `git remote add handiz https://github.com/MohammadRstm/handiz-system-api.git`, then

```bash
git fetch handiz
git checkout -b MR-<what> origin/master
git cherry-pick <commit>...        # only the commits ID wants
```

and open a normal PR in ID-Indetails-api.

## What stays where

- The demo-mode code (`Demo:Enabled`, the access code, Sign in as, Reset demo, the made-up Meta and analytics) is in
  both repositories. It is off in ID unless its `.env` turns it on, which it never does.
- The demo's name ("BAD.") and what it hides (Execution, and a Design project's BOA) are the demo's own: the client's
  `brand.ts`, `shownDomains.ts`, `index.html`, offline page and manifest, and the names, `Proton:HiddenDomains` and
  `Proton:HiddenPermissions` in `deploy/docker-compose.demo.yml` ([demo.md](demo.md)). Keep them when ID changes the same
  lines. Both settings are off by default.
- Proton searching the web for a person, a company or a project by name when asked (23 Dec 2026, `persona.md`, "Beyond the company") is the demo's own
  for now: ID's Proton keeps every name out of its searches.
- So are the tools shown by name and the answers typed out (23 Dec 2026): `ProtonToolNames.cs` and the status event's `tool`
  here, `useTyping.ts` in the client.
- And a question that grows into an investigation, with no empty answers and the run log (24 Dec 2026):
  [proton.md](proton.md#how-far-a-question-goes), `ProtonExecutionBudget.cs`, `Proton:Investigation`. With it go the sums'
  own limit (`IProtonTool.Computes`) and the `ProtonUsageDiagnostics` migration, which adds one nullable column. Nothing in
  it depends on demo mode, so ID can cherry-pick these commits. Take the migration as it is, never generated again there:
  under another name, ID's copy would add the column a second time here when it is merged back. It is dated between ID's
  `SupplierOrders` (which the demo leaves out) and `WorkEntryRefusals`; a database that already has the later one still
  gets it, since EF Core applies whatever its history lacks, and they touch different tables. In the model snapshot keep
  both sides.
- And long chats summarised instead of cut (24 Dec 2026): [proton.md](proton.md#what-a-chat-remembers), `ProtonContextKeeper.cs`,
  `Proton:Context`. It builds on the commits above, has no migration and doesn't depend on demo mode. ID sets neither of
  the two limits it replaces, so nothing changes in ID's `.env`.
- To take all of that into ID, cherry-pick in this order: `fe7efa86` (the tools by name, which the rest is written on),
  `3d5b4b2f`, `88253019`, `fe99321c`, `26c52f4c`, `343b068e`. Tried on ID's `8a15e76a`: in the code only one line has to go,
  twice, the check on `HiddenDomains` in `ProtonServiceCollectionExtensions.cs`, which is the demo's. The docs conflict too:
  keep ID's and bring over the sections named above.
- The opportunity board (28 Dec 2026, [lead-search.md](lead-search.md#opportunities)) is here only until the owner has tried it.
  Nothing in it depends on demo mode. Sent to ID, its `Opportunities` migration goes as it is, never generated again there.
  Its reminder, clean-up and pipeline counts (`MR-Opportunities-Reminders`, 30 Dec) go with it and add no migration; its
  samples in `deploy/demo-seed` and the "Sample data" label are the demo's.
- BAD's public website is its own repository, `bad-website`, published to the demo server by its own Publish workflow
  from commit `1929e6b` (the version that reads this API's public website endpoints).
