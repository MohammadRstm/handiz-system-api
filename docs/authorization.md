# Authorization and permissions

Endpoints never ask for a role. They ask for **permissions**. A role only supplies a person's *default* permissions, and super admins (or anyone they delegate to) can give individual people more or fewer.

## Where permissions are defined

| File | Holds |
|---|---|
| `Constants/PermissionCodes.cs` | Every permission code (`resource:action`) |
| `Constants/PermissionCatalog.cs` | Each permission's description, the domain it is limited to (if any), and the **role defaults** |

The catalogue is seeded into `permissions` and `role_permissions`. Role defaults are fixed and can't be edited from the app; changing them is a migration and needs approval like any database change.

| Role | Defaults |
|---|---|
| Super admin | Every permission, in both domains and at company level, except logging their own hours |
| Admin | Everything except the company permissions (`company:view`, `overhead:manage`, `salary:view`, `company_settings:manage`, `working_time:manage`, `schedule:manage`, `hours:excuse`, `time_off:decide`, `salary_advance:manage`, `employee:invite_super_admin`, `permission:manage`, `exchange_rate:manage`, `overhead_category:manage`, `session:manage`, `employee:change_email`, `proton_budget:manage`, `higgsfield_budget:manage`), money and hiring (`financial:view`, `financial:write`, `invoice:create`, `invoice:send`, `invoice:void`, `payment:record`, `payment:void`, `billing_settings:manage`, `expense:manage`, `project:pricing_manage`, `boq:create`, `employee:invite`, `employee:pay_manage`), writing in Announcements (`message:announce`), making and managing chat groups (`message:manage_groups`), choosing and publishing what clients see (`client_portal:manage`), approving and publishing social media posts (`social:publish`), Lead Search (`lead_search:view`, `lead_search:run`), keeping the BOA (`boa:manage`, Design), the memory file Proton keeps about a person (`proton_memory:use`), and logging their own hours. They run their domain's projects, clients, requirements, project files, site expenses, labour and people without seeing any money; a super admin can grant any of these to one admin by hand |
| Employee | `project:view`, `requirement:view`, `requirement:complete_own`, `meeting:create`, `work_entry:create`, `work_entry:view_own`, `time_off:request`, `labour_report:create`, `site_log:create` |

A permission limited to a domain (for example `material:create` for Execution) is only part of a role's defaults for people of that domain.

**BOQ authors.** `boq:create` is not limited to a domain: it is granted person by person, to people of either business, and holding it does not open Execution (it is not a permission of Execution's, so it does not make Execution visible). It reaches one thing there: `GET /api/boq-sites` lists Execution's active client sites by name, location and status, and the BOQ endpoints accept the holder on those sites only. On such a site the service lets them read only their own internal drafts, so a holder who does not see Execution sees nothing else of the site. The site's owner reaches the same endpoints through `project:view`, and the service decides what they may read and write: a submitted draft, not a private one. The rules are in [execution.md](execution.md#internal-drafts-private-and-submitted).

**The website** is a domain too, but not a business. `website:view`, `website:manage` and `website_analytics:view` are limited to it: only its own staff (admins whose home domain is `website`) hold them by default, and those staff hold nothing else: the permissions that apply in either business aren't theirs ([website.md](website.md#the-website-domain)).

**Social media** is a service like the website. `social:view`, `social:manage`, `social:publish`, `social_analytics:view` and `social_enquiries:view` (the website's enquiries, people's details; 11 Dec 2026) are limited to it. Its own staff (admins whose home domain is `social`) hold `social:view`, `social:manage`, `social_analytics:view` and `social_enquiries:view` by default, and **`proton:use`** (since 7 Dec 2026, `PermissionCatalog.ServiceStaffHold`: the one permission of no domain that a service's staff hold; the website's staff hold none). They hold nothing else: they draft posts and ask Proton, and `social:publish` (approving, scheduling and publishing, the settings and the connection check) is the super admins', given by hand to whoever should approve ([social-media.md](social-media.md#the-social-media-domain)).

`higgsfield_budget:manage` (15 Dec 2026, Money sensitivity) is a company permission, limited to no domain: it shows what Higgsfield spends making media for social posts and sets its monthly cap, and only super admins hold it by default. Making media still needs `social:manage` ([social-media.md](social-media.md#spending-and-the-cap)).

**Lead Search** is a service too (`leads`). `lead_search:view` and `lead_search:run` (Money sensitivity: it pays outside providers) are limited to it, and only super admins hold them by default (`PermissionCatalog.LeadSearchAccess`): not even Lead Search's own admins do until a super admin grants them ([lead-search.md](lead-search.md#the-lead-search-domain)). The opportunity board's `opportunity:view` and `opportunity:manage` (28 Dec 2026) are limited to it too, held by super admins only, and apart from `lead_search:run` because that one spends money. `opportunity:view` shows people's contact details ([lead-search.md](lead-search.md#opportunities)).

**Talent** is a service too. `talent:view` and `talent:manage` are limited to it. Its own staff (admins whose home domain is `talent`) hold both by default and nothing else, not even `proton:use`; super admins hold both ([talent.md](talent.md#the-talent-domain)).

**Only employees log hours.** Admins and super admins are paid a fixed salary, so they never hold `work_entry:create`, `work_entry:view_own` or `time_off:request` (`PermissionCatalog.OwnWork`; time off is asked for by Design employees only), whatever their personal changes say: the role defaults leave them out, `EffectivePermissions` drops them, and granting them to an admin changes nothing. They come with the employee role, so they don't count when the automatic role change compares someone's permissions with the other role's defaults.

**Time off** ([time-off.md](time-off.md)) has two permissions: `time_off:request` (limited to Design, held by employees only) asks for days off and takes a pending request back; `time_off:decide` (a company permission with Pay sensitivity, held by super admins like `hours:excuse`) approves, declines and rejects requests, receives the time-off alerts and sees the time-off activity.

**Salary advances** ([company.md](company.md#salary-advances)): anyone with pay set asks for one and sees their own, with no permission (`/api/me/salary-advances`). `salary_advance:manage` (a company permission with Pay sensitivity, held by super admins and grantable by hand) gives them out, approves and declines requests, changes their months, cancels and settles them, and receives the requests, withdrawals and unsettled leavers as notifications. Whoever holds it decides only for the domains they see, never their own advance, and a super admin's advance only with `employee:invite_super_admin` too. `salary:view` alone reads the list.

## How a user's permissions are worked out

`Business/Auth/EffectivePermissions.cs`, in this order:

1. **Super admin:** every permission. Nothing can be added or removed, and personal changes never apply.
2. **Everyone else:** the role's defaults for their home domain,
3. plus their **grant** overrides, minus their **revoke** overrides (`user_permission_overrides`).

The result is a `UserAccess`: the permissions, whether the user is a joker, and the domains they can see.

- **Joker:** an admin or employee whose permissions differ from their role defaults. Calculated, never stored.
- **Visible domains:** the user's home domain, plus any other domain as soon as they hold one of its domain-limited permissions (for example a Design admin granted `project:pricing_manage`, or `website:manage`, which opens the website, or `social:view`, which opens social media). `UserAccess.VisibleBusinesses` is the same list without the services (the website and social media). From then on their data is no longer limited to one domain; *what* they can do in it is still decided by the permissions they hold. The other domain's role defaults are **not** switched on; each permission must be granted.
- **Deactivated accounts** hold nothing.

## Changing someone's permissions

| Method and path | Access | Purpose |
|---|---|---|
| `GET /api/me/permissions` | Signed in | The caller's permissions: each one's code, description, `explanation` and `source`: `role`, `granted` (given on top of their role) or `removed` (their role gives it, but it was taken away, so they don't hold it) |
| `GET /api/permissions` | `permission:manage` | Every permission, its description and `explanation` (what it lets someone do, from `Business/Auth/PermissionExplanations.cs`), domain and the roles that hold it by default |
| `GET /api/users/{userId}/permissions` | `permission:manage` | Role defaults, overrides, effective permissions, joker flag and visible domains |
| `PUT /api/users/{userId}/permissions` | `permission:manage` | Applies a list of changes in one go |

```json
{ "changes": [
  { "code": "salary:view", "action": "grant", "reason": "Handles payroll" },
  { "code": "invoice:void", "action": "revoke" },
  { "code": "client:manage", "action": "reset" }
] }
```

`grant` and `revoke` set whether the person holds the permission; `reset` returns it to the role default. Only differences from the role defaults are stored, so granting something the role already gives, or resetting everything, leaves no overrides and the person is no longer a joker.

Rules (`Business/Auth/PermissionChangePolicy.cs`):

- A super admin's permissions can't be changed (`403 permissions_locked`).
- Nobody changes their own permissions (`403 permission_change_not_allowed`).
- Deactivated accounts can't be changed (`422 user_deactivated`). Invited ones can, so access is ready when they sign up.
- `permission:manage` is itself grantable, so super admins can **delegate**. A delegate who isn't a super admin may only grant, revoke or reset permissions they hold themselves (`403 permission_change_not_allowed`), so nobody can hand out more than they have.
- The same holds for the other ways of handing permissions out. Inviting someone needs every default of their role in the domain they join (`403 invitation_not_allowed`), and so does giving someone a new role or moving them to the other domain (`403 permission_change_not_allowed`). Both also drop the person's personal changes; when the new defaults include a permission taken from them by hand, that would give it back, so it also needs `permission:manage`. Super admins hold everything.
- **One permission of the other domain opens that domain.** Granting a permission limited to the other domain (for example `material:create` to a Design admin) makes its data visible to them, and then every permission they hold that isn't limited to a domain (`project:edit`, `financial:view`, `invoice:void` and so on) applies there too. Grant such permissions only to people trusted with that domain. Making permissions domain-aware is a planned change.
- A person in a domain the caller can't see reads as `404`.
- Unknown permission codes answer `400 unknown_permission`.

Every change that actually changed something writes an `activity_events` row (`permission_granted`, `permission_revoked`, `permission_reset`), with the target as the subject, the caller as the actor, and the permission and reason in the payload.

## Automatic role changes

When a change leaves an admin or employee holding **exactly** the default permissions of the other role in their domain, they take that role at once:

- An employee granted every admin default (and nothing else) becomes an **admin**.
- An admin revoked down to exactly the employee defaults becomes an **employee**.

Their overrides are cleared, because the new role's defaults now describe them, so they are no longer a joker. The change writes `role_auto_promoted` or `role_auto_demoted`, and the response's `previousRole` says what they were. After a promotion, `fixedPayFrom` is the first of this month: their pay is a fixed salary from then on, so the client asks the caller to confirm it (the pay in force is `GET /api/employees/{id}/pay`; see [employees.md](employees.md#changing-a-role)). Nobody is ever moved into or out of the super admin role automatically; super admins are only created by invitation.

The check runs only when someone's permissions are changed, never on ordinary requests. It compares two small sets in memory inside the same transaction. The person's `users` row is locked (`SELECT … FOR UPDATE`) for the duration, so two simultaneous changes to the same person are applied one after the other and the check always sees the final set.

**Manual role changes** (`PUT /api/employees/{id}/role`) and moves to the other domain clear the person's overrides, so the new role's defaults take over (see [employees.md](employees.md)).

## Protecting an endpoint

```csharp
[HasPermission(PermissionCodes.InvoiceVoid)]                  // must hold this one
[HasAnyPermission(PermissionCodes.A, PermissionCodes.B)]      // must hold at least one
```

- Both also require a signed-in user who has replaced any generated password.
- `PermissionHandler` loads the user's access **by user id from the database**, never from the role in the token. A grant, revoke or automatic role change applies on the user's very next request; the role claim in an older token is informational only.
- For finer rules (which domain, which record), services call `IPermissionService.GetAccessAsync(currentUser.Id)` and use `UserAccess.Has(...)` and `UserAccess.CanSee(domain)`. Records in a domain the caller can't see must read as not found.
- **Services check the endpoint's permission too.** A service that reads money, pay, people, reports or everyone's work calls `actor.Require(...)` (`Business/Auth/AccessChecks.cs`) with the permission its endpoint's attribute asks for: `403 forbidden`, as the attribute answers. The attribute stays the first gate; the service's check stops a caller that isn't that endpoint (a job, a hub, another service, a new endpoint missing the attribute). A method reached from two endpoints takes either one's permission (the employee profile also answers `employee:change_email`, which returns it after a change).

## Caching

`PermissionService` caches the catalogue and role defaults (they only change by migration) and each user's access for 10 minutes. A user's cached access is dropped whenever their overrides or role change through the API. Anything that changes a user's role, domain or status must call `IPermissionService.Forget(userId)`; the people-management endpoints already do.

When a person's access isn't cached, the requests that arrive together (a page opening sends 10 to 15) share one load (`PermissionLoads`). A `Forget` during that load takes it off the list, so what it read isn't kept.

The cache is in-process. Running more than one API instance would need a shared cache or a per-user version stamp.

## Client portal

Client portal endpoints (`/api/portal/*`) use their own token scheme and the `Portal` policy; staff permissions never
apply to them, and client tokens never pass a staff endpoint. Inviting clients and ending their access needs
`client_access:manage` (Design only), which also shows the client portal and its preview. Choosing which project files
the client sees, the hero, the introduction and publishing need `client_portal:manage` (Design only; super admins by
default). See [client-portal.md](client-portal.md).

## Project files

Every Design project's files are open to anyone with `project:view` who can see Design: they see them, add more and
reply to comments. Changing a file is for whoever uploaded its current file, or for holders of `project_files:manage`
(Design only; admins and super admins by default), who also reorder sections and start a file's comments. See
[client-portal.md](client-portal.md#project-files).
