# Social media

The company's posts on its own platforms, planned and published from one place: the app's **Social media** area.
Facebook and Instagram come first, straight through Meta's API. It is being built in phases
([What is built, and what comes next](#what-is-built-and-what-comes-next)); this page covers what the API does today.

Code:
- `Controllers/SocialController.cs`, `SocialAssetsController.cs`, `SocialPostsController.cs`,
  `SocialCalendarController.cs`, `SocialCampaignsController.cs` and `SocialAnalyticsController.cs`;
- `Services/Social/` (the settings, the connection, the library, posts, the publisher, and `MetaGraphClient`, the
  only code that talks to Meta);
- `Business/Social/SocialRules.cs`, `SocialMediaRules.cs`, `SocialPostRules.cs` and `SocialPostFlow.cs`;
- `Repositories/Social/`;
- `Jobs/SocialMediaWorker.cs`, `Jobs/SocialMediaCleanupJob.cs`, `Jobs/SocialPublishJob.cs` and
  `Jobs/SocialConnectionJob.cs`;
- the tables `social_settings`, `social_accounts`, `social_uploads`, `social_assets`, `social_posts`,
  `social_post_media`, `social_post_targets`, `social_renders`, `social_campaigns`, `social_published_items`,
  `social_post_metrics`, `social_account_metrics`, `social_account_breakdowns`, `social_audience_snapshots`,
  `social_follower_hours`, `social_ad_breakdowns` and `social_metric_checks`;
- Proton's part: `Proton/Tools/SocialTools.cs` and `SocialAdTools.cs` (reads), `Proton/Actions/SocialActions.cs`,
  `SocialSchedulingActions.cs`, `SocialAdActions.cs`, `SocialContactActions.cs` and `SocialManageActions.cs` (cards and the
  two scheduling tools), and `Proton/Prompts/social.md`.

The website's footer links (`website_social_links`, "social links") are a different thing: they belong to the Website
area ([website.md](website.md)).

## Who

| Permission | Lets you |
|---|---|
| `social:view` | See the Social media area, read-only |
| `social:manage` | Add media to the library, write draft posts and send them for approval |
| `social:publish` | Approve, schedule and publish posts, check the connection to Meta and change the settings |
| `social_analytics:view` | See how the posts and accounts do ([Analytics](#analytics)) |

All four are limited to the `social` domain. Nothing reaches a platform without `social:publish`.

## The Social media domain

Social media is a domain of its own, a **service** like the website (`DomainCodes.Social`, in `DomainCodes.Services`):
it has no projects, clients or money.
- **Its staff** are admins whose home domain is `social`. It has no employees: inviting one, or making one of its
  admins an employee, is refused with `403 invitation_not_allowed` or `422 not_for_this_domain`.
  - Their defaults are `social:view`, `social:manage` and `social_analytics:view`: they draft and see how their posts
    do, and someone else approves.
  - **They also hold `proton:use` by default** (decided 7 Dec 2026), so they ask Proton, which drafts and schedules
    their posts. It is the one permission of no domain that a service's staff hold
    (`PermissionCatalog.ServiceStaffHold`, read by `EffectivePermissions.RoleDefaults`); the website's staff hold
    none. A super admin can still take it from one person on the Permissions page.
  - They hold no project, client or team permission. Proton reaches only what the person could open themselves, so
    it shows them nothing of the businesses' projects, clients or money.
  - They see only social media (`visibleDomains: ["social"]`).
  - They are paid a fixed salary like any admin, and they aren't moved (moving is between Design and Execution only).
- **`social:publish` is the super admins' by default**, and given by hand to whoever should approve posts, the way
  `client_portal:manage` is (`PermissionCatalog.SocialPublishing`).
- **Anyone else** given one of the three keeps their business and also sees social media (`visibleDomains` gains
  `social`).
- The businesses' pages (dashboard, finance, domain settings) answer `404` for `social`.

## Settings

One row at most (`social_settings`); until it is saved, the defaults apply.

| Setting | Default | What |
|---|---|---|
| `keepOriginals` | `true` | Whether a picture or video is also kept exactly as it was uploaded, beside its working copy |
| `retentionDays` | `90` | How many days media stays in storage after its post was published, or after its upload if it was never used. From 30 to 730 (`SocialRules`, and a check on the table) |

| `logo` | none | The library picture the image editor offers as the company's logo ([The image editor](#the-image-editor)) |
| `captionSignOff` | none | A closing line the composer can add to a post's text, up to 500 characters |

`keepOriginals` is read when a library item is prepared, so a change applies to what is added from then on.
`retentionDays` is read by every clean-up, so a change applies to everything in the library at once.
The first two are saved together, and the last two together, so saving one pair never clears the other.

## The connection

Hourline publishes with **one access token set on the server**, the company's own. There is no "Connect" button, and
no token is ever stored in the database, returned by the API or logged.

A **check** (`POST /api/social/connection/check`) asks Meta three things and publishes nothing:
1. **The token** (`debug_token`, asked as the app): whether Meta still accepts it, what it may do and when it ends.
2. **The Page** set on the server: its name, the Instagram professional account linked to it, and whether the token can
   get the Page's own token, which publishing needs. That token is never kept.
3. **Instagram's allowance**: how many posts it took from the API in the last 24 hours, of how many it allows.

What it finds (`SocialRules.Check`, pure):
- **Each account** is kept in `social_accounts` with a status:

  | Status | Meaning |
  |---|---|
  | `ok` | Hourline can publish to it |
  | `needs_attention` | Something has to be fixed first; `statusNote` says what (a missing permission, a token that can't publish to the Page) |
  | `disconnected` | Meta no longer returns it: another Page was set, or the Instagram account was unlinked. It stays, because its posts will point to it |

  - Publishing to the Page needs `pages_manage_posts` and `pages_read_engagement`.
  - Instagram needs `instagram_basic` and `instagram_content_publish` on top, and whatever stops the Page stops
    Instagram too, since it is published through the Page.
- **Problems** that aren't one account's come back as `problems`, in words to show:
  - Meta no longer accepts the token;
  - Meta refused the app ID or secret;
  - Meta couldn't open the Page;
  - no Instagram account is linked;
  - the token ends within 14 days;
  - the token can publish but can't read figures: it lacks `read_insights`, or `instagram_manage_insights` when an
    Instagram account is linked. The accounts stay `ok`, since posts still go out;
  - Meta has blocked the app itself (its error 200, "API access blocked"): said in those words, apart from a wrong app
    ID or secret, with where to look in Meta.

  With the token refused or the Page unreadable, the accounts already known become `needs_attention`.
- **A refusal from Meta is a finding, not a failure:** the check still answers `200`. Only a Meta that can't be reached,
  is failing or is limiting requests fails it (`503 social_unavailable`), and then nothing is changed.

`GET /api/social/connection` never asks Meta. It returns the stored accounts, with the last check's `problems`,
`tokenExpiresAt` and `instagramQuota`. Those three are the same for everyone who may see them, so they are kept in
memory from one check to the next and are empty after the API restarts, until the next check.

**The daily look.** `SocialConnectionJob` runs the same check once a day (the first ten minutes after start-up), so
a token that ended or lost a permission is found before a scheduled post fails on it. While it finds a problem or an
account that needs attention, holders of `social:publish` get `social_connection_problem`, once a day. A Meta that
can't be reached teaches nothing and tells nobody.

## Endpoints

| Endpoint | Permission | What |
|---|---|---|
| `GET /api/social/settings` | any of the three | `{ keepOriginals, retentionDays, minRetentionDays, maxRetentionDays, updatedAt, logo, captionSignOff, maxSignOffLength }`; `updatedAt` is null while the defaults apply. `logo` is `{ assetId, name, width, height, thumbnailUrl, url, linksExpireAt }` or null |
| `PUT /api/social/settings` | `social:publish` | `{ keepOriginals, retentionDays }`, both each time |
| `PUT /api/social/settings/branding` | `social:publish` | `{ logoAssetId, captionSignOff }`, both each time; null or empty clears |
| `GET /api/social/connection` | any of the three | `{ configured, accounts, problems, tokenExpiresAt, instagramQuota, checkedAt }`. `configured` is false, and the rest empty, until Meta's settings are on the server. An account is `{ id, platform, externalId, name, username, status, statusNote, lastCheckedAt }` |
| `POST /api/social/connection/check` | `social:publish` | Asks Meta and answers the same shape. `503 social_not_configured` until the server's settings are in |

## The library

The pictures and videos posts are made from ([Video](#video) says what differs for a video). The files live in the content store
([content-storage.md](content-storage.md)), under keys that start with `social/`, never on the API's disk.

**What it takes:** JPEG, PNG and WebP pictures of at most 64 MB, and MP4 and MOV videos (`SocialMediaRules`). What a
file is comes from its name's extension, checked against its first bytes once it has arrived, as for project files. An
iPhone HEIC photo is refused with a note to save it as JPEG.

**How a picture arrives** (`SocialUploadService`, the same way a project file travels):
1. `POST /api/social/assets/uploads` writes a `social_uploads` row and starts the upload in the store. The same
   `clientToken` from the same person is the same upload.
2. The browser asks for links (`…/parts`) and sends the file's parts straight to the content store.
3. `…/complete` joins the parts and checks what arrived: its size against the one announced
   (`409 social_upload_incomplete` while parts are missing) and its first bytes against its name
   (`400 social_file_content_mismatch`; the object is deleted). The item is then in the library as `processing`.

Only the person who started an upload can carry it on, complete or cancel it; anyone else reads `404`.

**Preparing** (`SocialMediaProcessor`, run by `SocialMediaWorker`, one item at a time since the API has 2 GB of
memory). The worker is woken when an item arrives and looks again every minute, which picks up what a restart left
waiting. Each item gets:

| Kept | What |
|---|---|
| The **original** | The file exactly as it arrived. Kept only while `keepOriginals` is on |
| A **working copy** | At most **4096 px** on its longest side: enough for every platform's shape, and a size every phone's browser can edit. JPEG at quality 90, or PNG when the picture has a see-through pixel (a logo) |
| A **thumbnail** | WebP, at most 480 px |

- Both copies are upright, in sRGB, and carry none of the camera's data (the place a photo was taken, the device):
  a working copy is what ends up posted.
- **Large originals:** an original may declare up to 110 megapixels (a 100 MP camera). A JPEG that large is read at
  a fraction of its size, so no more than 50 MP is ever held in memory; a PNG or WebP over 50 MP is refused.
- **A picture that can't be read** becomes `failed` with a note, and nothing of it stays in storage. It is listed for
  a day, so whoever added it sees why.
- **A content store that can't be reached** leaves the item waiting for the next try.

**Links.** The API never serves the bytes. A list gives each ready item a signed link to its thumbnail, and
`GET …/{id}` one to its working copy, both for `Social:Media:PreviewLinkMinutes` (60). `GET …/{id}/link` gives a
download link for 5 minutes: the working copy, or the original with `original=true` while it is kept
(`422 social_asset_not_ready` otherwise).

**Website pictures.** `GET /api/social/assets/website-pictures` lists the pictures of the **published** website
projects (card, page, gallery and concept pictures, each once), saying which the library already has, and
`POST …/website-pictures/import` copies the chosen ones in. A draft project's pictures aren't public yet, so they
aren't offered and are refused. A picture already brought in is left alone. The item is named after its project
("Villa Rizk (gallery picture)") and takes the picture's description as its note.

### Clean-up

`SocialMediaCleanupJob` runs `SocialMediaMaintenance.CleanUpAsync` every hour (the first run an hour after
start-up):
- **Media kept past its days.**
  - An item no post uses is removed `retentionDays` after it was added, with its original, working copy and
    thumbnail.
  - An item in a post that hasn't finished going out (a draft, one waiting or on its way) is never removed
    (`inUse`). Neither is the company's logo, for as long as it is the logo.
  - An item whose posts have gone out is removed `retentionDays` after the last of them. Its thumbnail is kept, so
    the post still shows what it was.
  - `deletesOn` tells the library when each item goes; it is null while the item is in use.
- **What was made ready for a post** (`social_renders`) is deleted `retentionDays` after the post went out or
  failed.
- **Failed items** are removed a day after they were added.
- **Uploads.** One with nothing sent for `Social:Media:UploadInactivityHours` (24) is abandoned: its parts are freed
  and its row removed. The row of an upload that ended (completed, cancelled, refused) goes a day later.

An item's row is changed and saved before its objects are deleted, so a failure half way leaves an object nothing
points at, never an item whose file is gone.

### Library endpoints

All under `/api/social/assets`. Reading needs any of the three permissions; everything else needs `social:manage`.

| Endpoint | What |
|---|---|
| `GET ?search=&source=&status=&kind=&page=&pageSize=` | A page, newest first (60 by default, at most 100), narrowed by words in the name, note or credit, and to `photo` or `video`. With `usage` (items and bytes in storage), `storageReady`, `canManage`, `retentionDays`, `acceptedExtensions`, `maxBytes` (a picture), `maxVideoBytes` (0 while the server takes no videos) and `linksExpireAt` |
| `GET /{id}` | The item, with `workingUrl` and `workingContentType` |
| `GET /{id}/link?original=` | `{ url, expiresAt }` to download it |
| `PUT /{id}` | `{ name, note, credit }`, all three each time; an empty note or credit clears it |
| `DELETE /{id}` | Removes the item and deletes its files. `422 social_asset_in_use` while a post that hasn't finished going out holds it |
| `POST /uploads`, `POST /uploads/{id}/parts`, `POST /uploads/{id}/complete`, `DELETE /uploads/{id}` | The upload, as above. Starting answers `201` with `{ uploadId, partSize, partCount }` |
| `GET /website-pictures`, `POST /website-pictures/import` | `{ fileIds }`, at most 50 at a time; answers the items added |

An item is `{ id, kind, status, failureNote, source, name, width, height, durationSeconds, originalBytes, storedBytes,
hasOriginal, note, credit, uploadedBy, createdAt, inUse, deletesOn, thumbnailUrl }`.

### Configuration (`Social:Media`)

| Setting | Default | Notes |
|---|---|---|
| `WorkerEnabled`, `CleanupEnabled` | `true` | The integration tests switch both off and run them by hand |
| `PartLinkMinutes` | `60` | How long a link to send one part works |
| `PreviewLinkMinutes` | `60` | How long a thumbnail's or working copy's link works |
| `DownloadLinkMinutes` | `5` | How long a download link works |
| `UploadInactivityHours` | `24` | When an unfinished upload is abandoned |
| `FfmpegPath`, `FfprobePath` | `ffmpeg`, `ffprobe` | The two programs videos are read and made with (the API's image has them). Empty turns videos off |
| `VideoTimeoutMinutes` | `30` | How long ffmpeg may work on one video (1 to 240) |
| `MaxVideoMegabytes` | `1024` | The largest video the library takes (16 to 4096) |

The library needs the content store: with `ContentStore:Provider` `None`, lists still answer (`storageReady: false`)
and anything that would send or open a file answers `503 content_storage_unavailable`.

## Posts

A post is what goes out: a text, pictures from the library in order (or one video, see [Video](#video)), and one
**target** for each place it goes (`social_posts`, `social_post_media`, `social_post_targets`).
- **A target** is an account and a placement: `feed` (a post), `story` or `reel`, on Facebook and on Instagram. A
  target may carry its own text; without one it takes the post's.
- **A picture** carries a description for people who can't see it (alt text), and stays a library item: the post
  points at it, and holds no copy until it is made ready (below).
- **A pillar** is the kind of content a post is ("Projects", "Team"): free text of at most 40 characters, offered back
  from the ones already in use.

**Where a post stands:**

| Status | Meaning |
|---|---|
| `draft` | Being written. It can be changed, removed, sent for approval or sent out |
| `awaiting_approval` | Its writer sent it to whoever publishes, with the time they would like, if any |
| `scheduled` | It has a time and waits for the publishing job. "Publish now" gives it the present moment |
| `publishing` | Its targets are going out |
| `published` | Every target is out |
| `partly_published` | Some targets are out and others failed, or one can't be told |
| `failed` | No target went out. It can be changed (which makes it a draft again), removed or sent again |

A post is **locked** once it starts going out: it can't be changed or removed (`422 social_post_locked`). One that is
out stays for good, with its text, links and thumbnails. Instagram's API can't delete a post, so removing one that is
out is done on the platform. Until then it follows the steps of [Approval and scheduling](#approval-and-scheduling).

**The checks** (`SocialPostRules.Check`, pure) come back with every post as `problems` (it can't go out) and `warnings`
(worth a look, stops nothing), in words to show. Sending a post with a problem is refused
(`422 social_post_not_ready`, naming each).
- No target; more than 20 pictures; a picture still being prepared, or whose files have left storage.
- An account that isn't `ok` ([The connection](#the-connection)).
- **A story** takes exactly one picture or one video.
- **A video** has its own checks ([Video](#video)).
- **Instagram** needs at least one picture, at most `Social:Publishing:InstagramPictures` (10) in a post, each at least
  320 px wide once fitted; a caption of at most 2,200 characters with at most 30 hashtags and 20 mentions.
- **A Facebook post** needs a picture or some text, of at most 63,206 characters.
- Warning: pictures without a description.

**How a picture is fitted** when nobody edited it (`SocialPostRules.Fit`, shown by the API as `feed` and `vertical` on
each picture, so the composer previews exactly what will go out):
- **For a feed post**, a picture whose shape is between 4:5 and 1.91:1 is kept whole. A taller or wider one loses the
  same amount from both ends, down to the nearest of the two. It is then made at most 1440 px wide.
- **For a story**, it is cut to 9:16 around its centre and made at most 1080 px wide.
- Nothing is ever enlarged.

**Made ready** (`SocialRenderer`, `social_renders`): the first time a target needs a picture in a shape, the fitted
picture is written to the content store as a JPEG (quality 90, lowered in steps until it is under Instagram's 8 MB),
under `social/renders/`. It is made once per picture and shape and reused by every target and every new try. Taking a
picture out of a post, or removing the post, deletes what was made ready for it.

**The library and posts.** A picture in a post that hasn't finished going out can't be removed from the library
(`422 social_asset_in_use`), and the clean-up leaves it alone ([Clean-up](#clean-up)).

## Video

A video is a library item like a picture, and a post holds **one video and nothing else**. It goes out as a **reel** or
a **story**, on Facebook and on Instagram; never as a feed post.

**In the library** (`SocialMediaProcessor`, with ffmpeg through `SocialVideos`). The library takes MP4 and MOV files of
at most `Social:Media:MaxVideoMegabytes` (1,024 MB) and at most 15 minutes. A video is worked on as files in a
temporary folder, never in memory. It gets:

| Kept | What |
|---|---|
| The **original** | As it arrived, only while `keepOriginals` is on |
| A **working copy** | An MP4 both platforms take: H.264 with AAC sound, no larger than full HD (1920 px on its longest side), upright, starting to play before it has fully arrived, with none of the phone's data (where it was filmed, the device). A rate outside 23 to 60 pictures a second (slow motion, a screen recording) is made 30 |
| A **thumbnail** | A picture taken a second in |

- Its `width` and `height` are the video's as it plays (a phone stores an upright video on its side), and
  `durationSeconds` its length.
- A file that isn't a video, is shorter than 3 seconds or longer than 15 minutes becomes `failed` with a note, like a
  picture that can't be read.
- **HDR videos** (an iPhone's default) are made ordinary without their colours being mapped, so they can look paler.
  Filming in SDR avoids it.

**In a post.** The checks (`SocialPostRules.Check`):
- A video shares its post with nothing; a reel takes exactly one video; a story one picture or one video; a feed post
  takes no video.
- **Length**, as it goes out: at least 3 seconds; a story at most 60; an Instagram reel at most 15 minutes; a Facebook
  reel at most `Social:Publishing:FacebookReelSeconds` (90: Meta's developer pages say so, while the app takes longer
  ones, so it is a setting).
- A reel's text is checked like a post's. A video has no description for people who can't see it: neither platform's
  API takes one.

**The cut** (`PUT /api/social/posts/{id}/media/{mediaId}/video`, `social:manage`): how the video goes out.

| Field | What |
|---|---|
| `start`, `end` | The part kept, in seconds. `end` left out keeps it to the end. At least 3 seconds |
| `fill` | `true` fills the 9:16 frame and crops what doesn't fit; `false` keeps the whole picture on a black ground |
| `coverAt` | The moment of the cut Instagram shows as the reel's cover, in seconds from the cut's start |
| `title` | Up to 60 characters shown over the first 4 seconds. Left-to-right letters only for now: Arabic and Hebrew would come out backwards and unjoined, so they are refused, not drawn wrong |
| `logo` | The company's logo ([The image editor](#the-image-editor)) in the upper right corner. Refused while the company has none |

- `DELETE` on the same address drops the cut. Both answer the post.
- **A video goes out as the library keeps it** when it is 9:16 and its cut changes nothing. Anything else needs a
  **file made for it**: a cut, or, for a video that isn't 9:16 and that nobody cut, the whole of it on a black ground.
- **Saving a cut makes nothing itself.** It writes what is asked for (`social_renders`, shape `vertical`, the cut as
  `design_state`) and wakes the library's worker, which makes the file (`SocialVideoRenderer`): ffmpeg takes far longer
  than a request should. The row carries the key its file will have and a size of **0 while it is being made** and
  **-1 when it couldn't be made**; no column was added for it.
- The worker also makes the file of a video nobody cut that isn't 9:16, once its post is waiting to go out.
- A file made for a cut that was changed meanwhile is thrown away: the row has a new key by then.
- **The title and the logo are drawn by the API as pictures** and laid over the video. No text of a person's is ever
  part of what ffmpeg is told.

A post's video is `{ kind: "video", durationSeconds, workingUrl, video: { state, seconds, cut, url } }`:

| `state` | Meaning |
|---|---|
| `as_is` | The library's copy goes out |
| `to_fit` | It isn't 9:16 and nobody cut it: it is set whole on a black ground when the post is sent |
| `processing` | Its file is being made |
| `ready` | Its file is made; `url` plays it |
| `failed` | Its file couldn't be made. The post can't go out (a problem says so) until its cut is saved again |

**ffmpeg is held in** as it is for Proton: local files only, read as MP4/MOV whatever they claim, a time limit
(`Social:Media:VideoTimeoutMinutes`), no shell, and a temporary folder that is always deleted. `SocialVideoRules`
(pure) builds every instruction it is given. With `FfmpegPath` empty the library takes pictures only and a cut answers
`503 social_video_unavailable`.

**Not built:** a cover on Facebook (it picks its own), a title in Arabic, sound of one's own, subtitles, and bringing
a video in from a project's files.

## Approval and scheduling

Writing a post and sending it out are two permissions, so a post passes from whoever drafts to whoever publishes
(`SocialPostFlow`, pure; `SocialPostService`).

| Step | Who | From | What happens |
|---|---|---|---|
| **Send for approval** (`…/submit`) | `social:manage` | `draft`, `failed`, or already waiting or scheduled (to ask for another time) | `awaiting_approval`. It may carry the time its writer would like (`scheduledAt`). Whoever publishes is told |
| **Set a time** (`…/schedule`) | `social:publish` | any status before going out | `scheduled` at `scheduledAt`. The same call gives a scheduled post another time |
| **Publish now** (`…/publish`) | `social:publish` | any status before going out | `scheduled` for this moment; the publishing job takes it at once |
| **Send back** (`…/return`) | `social:publish` | `awaiting_approval` | `draft`, with a note (up to 500 characters) that reaches its writer in their notification |
| **Back to drafts** (`…/withdraw`) | `social:manage` | `awaiting_approval`, `scheduled` | `draft`. The time it had stays, as the time asked for |

- **Approving is setting a time or publishing now.** There is no separate "approve": whoever does either stands behind
  the post (`approvedBy`), and if it was waiting, its writer is told.
- **Only a draft may fail the checks.** Sending for approval, setting a time and publishing are refused with the
  problems named (`422 social_post_not_ready`). So is any change to a post that is waiting or scheduled that would stop
  it going out: nothing of that change is kept, and the post is moved back to drafts to keep working on it.
- **Changing a scheduled post.** Whoever publishes changes it and it stays scheduled. Anyone else who changes it takes
  it back to `awaiting_approval`, with its time kept as the time asked for, and whoever publishes is told it changed.
- **A time** must lie at least a minute ahead and within 366 days (`400 validation_failed`, `scheduledAt`). Times are
  instants in UTC; the calendar says which company day and time each falls on.
- **Removing.** A draft, a failed post or one awaiting approval can be removed. A scheduled one is moved back to drafts
  first.
- **One change at a time.** Every step runs in a transaction that locks the post's row first, and the publishing job
  takes a post out of `scheduled` with one conditional update. So a post is never started while someone is changing or
  taking it back, and two people never change it at once: whoever comes second is refused (`422 social_post_locked`).
- **A post found too late.** If the API was down over a post's time and finds it more than
  `Social:Publishing:LateAfterMinutes` (60) late, it isn't sent: nobody expects this morning's post tonight. Its targets
  become `missed`, the post `failed`, and its people are told. It can be sent with "retry" or given a new time.

## Scheduling with a notice

Decided by the owner on 7 December 2026 (business-rules-review, S11): **Proton schedules posts when it is asked to,
for anyone who drafts, with no card.** The area's own admins and the super admins are told at once. **Nothing scheduled
this way goes out until one of them approves it** (changed 8 December 2026): the post keeps its time and waits; approving
is giving it its time, as for any post. If nobody approves it by its time, it doesn't go out and stays waiting until
someone approves it for a new time or moves it back to drafts.

| Endpoint | Permission | What |
|---|---|---|
| `POST /api/social/posts/schedule-with-notice` | `social:manage` | `{ posts: [{ postId, scheduledAt }] }`, 1 to 12. Answers `{ scheduled: [ids], notScheduled: [{ postId, reason }] }` |
| `POST /api/social/campaigns/scheduled` | `social:manage` | `{ campaign, posts: [{ post, scheduledAt }] }`: a campaign made with 1 to 12 posts, each given its time. Answers `201` with `{ campaignId, name, scheduled, notScheduled }` |
| `POST /api/social/campaigns/{id}/scheduled-posts` | `social:manage` | `{ posts: [{ post, scheduledAt }] }`: the same, added to a campaign that exists |
| `POST /api/social/campaigns/{id}/withdraw` | `social:manage` | Moves every scheduled post of the campaign back to drafts. Answers `{ moved }` |

The first three are what Proton's two scheduling tools call; no page of the client offers them.

- **Each post stands on its own.** One that can't be scheduled keeps where it stood and is named with why; the rest go
  on. A post without a time, in a campaign made this way, stays a draft.
- **What can be scheduled this way:** a draft, a post awaiting approval, and one already scheduled this way. **A post
  someone who publishes approved keeps the time they gave it** (`SocialPostFlow.CheckNotice`).
- **It still has to pass the checks**, and Meta has to be connected (`503 social_not_configured`).
- **A head start for whoever is told:** the time has to be at least `Social:Publishing:NoticeLeadMinutes` (30) from now
  (`CheckNoticeTime`), so the notice is worth something.
- **A cap:** one person schedules at most `Social:Publishing:NoticePostsPerDay` (50) posts a company day this way
  (`422 social_notice_limit`).
- **How it reads afterwards:** the post is `scheduled` with **no approver**. `submittedBy` is whoever asked, and
  `scheduledWithNotice` is true (on the post and on its row in lists). No column was added: a scheduled post with no
  approver is one scheduled with a notice.
- **The notice** is `social_posts_scheduled_by_proton`, one for the lot, to holders of `social:manage` or
  `social:publish` except whoever asked. Its subject is the campaign when the posts were made for one, otherwise the
  first post; its payload has `count`, `campaign`, `caption`, `postIds`, `day` and `time`.
- **Dismissing** is moving back to drafts: one post with `POST …/{id}/withdraw` (as always), or a campaign's scheduled
  posts with `…/campaigns/{id}/withdraw`. When someone else moves a post scheduled this way back, whoever asked is told
  (`social_post_returned`).
- **A change afterwards** follows the usual rule: by someone who publishes, the post is theirs now (they are its
  approver); by anyone else, it waits for approval.
- **It goes out only once approved.** The publishing job passes over a scheduled post with no approver
  (`SocialPostRepository.DueAsync`); once someone who publishes sets its time (`…/schedule`), it goes out then like any
  scheduled post. The post's page shows those people an **Approve** button, which keeps the time it had while that is
  still ahead.
- **Pictures still being prepared don't stop it.** Pictures Proton brings in from a project's files are prepared in the
  background for a few seconds, so scheduling this way lets that one problem pass
  (`SocialPostRules.BesidesPreparing`); approving checks the post in full.

## The calendar

`GET /api/social/calendar?from=&to=` (any of the three permissions) answers every post that goes or went out between
two company days, both included, 62 days at most:
- **Where a post sits:** when it went out (`publishedAt`) once it has, otherwise the time it is set or asked for. A
  draft with no time asked for isn't on the calendar; it is on Posts.
- **Each item** is `{ id, status, at, day, time, caption, pillar, pictures, thumbnailUrl, targets, byProton, canMove }`.
  `day` and `time` (`HH:mm`) are the company's, so no client works a time zone out. `canMove` says whether the caller
  may give it another time: someone who publishes sets it (`…/schedule`), anyone else who drafts asks for it
  (`…/submit`).
- **`holidays`** are the company holidays in the span (`{ day, name }`), so a post isn't planned onto one unnoticed.
- With `canManage`, `canPublish` and `linksExpireAt`.

`GET /api/social/calendar/grid` answers the Instagram profile as it will look: `upcoming` (posts with pictures still to
go to the Instagram feed at a set time, the last to go out first) then `published` (newest first), 18 of each, each
`{ id, status, at, caption, thumbnailUrl }`, with the account's name.

## Notifications

Sent by `SocialNotifier` under the `social` domain, so only people who can see the area receive them. The subject is
the post (`social_post`). A payload may quote the first 80 characters of the post's own text, which is on its way to
being public; a push never does.

| Kind | To | Payload |
|---|---|---|
| `social_post_submitted` | Holders of `social:publish`, when a post is sent for approval, or a scheduled one is changed by someone who doesn't publish | `caption`, `where`, `changed`, `scheduledAt`, `day`, `time` |
| `social_post_approved` | Whoever wrote and submitted it, when a post that waited is given its time or sent | `caption`, `scheduledAt`, `day`, `time` (all three null when it was sent now) |
| `social_post_returned` | Whoever wrote and submitted it | `caption`, `note` |
| `social_post_published` | Whoever wrote, submitted and approved it, when its last place is out. Whoever sent it out "now" isn't told it worked | `caption`, `where`, `platforms` |
| `social_post_failed` | The same three, always | `caption`, `where` (the places not out), `partly`, `unsure` |
| `social_post_missed` | The same three | `caption`, `scheduledAt`, `day`, `time` |
| `social_connection_problem` | Holders of `social:publish`, once a day while the daily look finds something | `problems` (how many) |
| `social_posts_scheduled_by_proton` | Holders of `social:manage` or `social:publish`, except whoever asked: once for all the posts of one request | `count`, `campaign`, `caption`, `postIds`, `day`, `time` |
| `social_plan_done` | Whoever started a "Plan with Proton" run, when it ends, unless they stopped it themselves. The subject is the run (`social_plan_run`); the client links it to the Calendar. Shown only while the reader holds `social:publish`. Never its cost | `status` (`done`, `failed`, `stopped`), `postsScheduled`, `campaigns` (how many), `failed` (how many campaigns failed) |
| `social_generation_done` | Whoever asked Higgsfield for something, when it is done, failed or was refused. The subject is the job (`social_generation`); the client links it to the library. Shown only while the reader holds `social:manage`. Never its cost | `status` (`done`, `failed`, `refused`), `kind`, `name` (the picture it was made from) |

- **Pushes** are their own category, `social`, which a person can mute ([notifications.md](notifications.md#categories-mutes-and-quiet-hours)).
  The phone app has no `social` Android channel yet, and a push on a channel a phone doesn't have is never shown, so
  these go on the `reminders` channel until the app adds one.
- **Reading again:** `social_post_submitted` and `social_connection_problem` are shown only while the reader still holds
  `social:publish`.
- **Live:** every change to a post sends the `social` signal ([messaging.md](messaging.md#live-updates)) to everyone
  holding one of the three permissions, so open pages load their posts again instead of asking every few seconds.

## The image editor

A post's picture is edited in the browser (the client's editor works on the picture's working copy) and the result is
sent back for one shape. The API keeps it as that picture's ready file, so what was edited is exactly what goes out.

| Endpoint (under `/api/social/posts/{id}/media/{mediaId}/renders/{shape}`) | Permission | What |
|---|---|---|
| `PUT` | `social:manage` | Multipart: `file` (a JPEG or PNG of the shape, up to 20 MB) and, optionally, `designState` (the editor's own saved state, as JSON, up to 512,000 characters). Answers the post |
| `GET` | any | `{ shape, width, height, edited, url, designState, linksExpireAt }`, to carry on editing. `404` while there is no ready file for the shape |
| `DELETE` | `social:manage` | Drops the ready file, so the picture is fitted automatically again. Answers the post |

`shape` is `feed` or `vertical`.

- **The shape is the edit's own** (`SocialPostRules.CheckEdited`): a feed picture must be between 4:5 and 1.91:1, a story's
  9:16 (one hundredth either way, for a crop rounded to whole pixels), and at least 320 px wide. Another shape is refused
  (`400 validation_failed`, `file`) rather than cropped again behind the editor's back.
- **Made ready like any other** (`SocialRenderer.Render`): decoded, made no wider than the platform shows (1440 px, or
  1080 for a story), and written as a JPEG under 8 MB with none of the file's own data in it. What the browser sent is
  never stored as it came.
- **The saved state** is kept as the editor sent it (`social_renders.design_state`) and handed back only to carry on
  editing. The API checks that it is JSON and never reads it. A ready file with a state is `edited`; one made
  automatically has none.
- **An edit is a change to the post**: it follows [Approval and scheduling](#approval-and-scheduling). It is refused once
  the post starts going out, and on a scheduled post it takes the post back to await approval unless whoever edits
  publishes.
- **A post's pictures** carry `feedRender` and `verticalRender` (`{ width, height, sizeBytes, edited, url }`) once there
  is a ready file: after an edit, or after the post went out.
- **The browser reads the working copy from the content store**, so the bucket's CORS rule must let the app's origin
  `GET` ([content-storage.md](content-storage.md)); it already does, for project files.

**The logo and the closing line** (`PUT /api/social/settings/branding`, `social:publish`, `{ logoAssetId, captionSignOff }`,
both each time):
- **The logo** is a ready picture of the library, which the editor offers to put on a picture. While it is the logo it
  is kept like a picture in a post that hasn't gone out: `inUse`, never cleaned up, and not removable
  (`422 social_asset_in_use`).
- **The closing line** (up to 500 characters) is a line the composer can add to a post's text: a slogan, how to reach
  the company, its usual hashtags.

## Campaigns

A campaign is a named run of posts about one thing, usually a project (`social_campaigns`): a name, a short brief of
what its posts are to say, and the project it is about. Its posts are ordinary posts that point at it
(`social_posts.campaign_id`); nothing of a campaign goes out by itself.

| Endpoint | Permission | What |
|---|---|---|
| `GET /api/social/campaigns` | any | The newest campaigns, each with its posts counted: `posts`, `drafts` (drafts and failed), `waiting` (awaiting approval, scheduled, going out), `out` (published in whole or in part). With `canManage`. A campaign's `websiteProject` carries `pictureFileId`, the project's card picture (or else its main photo) while it is published, served without sign-in at `/api/public/website/files/{id}`; the campaign pages show it |
| `GET /api/social/campaigns/{id}` | any | The campaign with its `posts` in the order they go out, the ones with no time last |
| `POST /api/social/campaigns`, `PUT …/{id}` | `social:manage` | `{ name, brief, websiteProjectId, projectId }`, all of it each time. Creating answers `201` |
| `DELETE …/{id}` | `social:manage` | Removes the campaign. Its posts stay, as posts of no campaign |
| `PUT /api/social/posts/{id}/campaign` | `social:manage` | `{ campaignId }`: puts a post in a campaign, or takes it out with null |
| `GET /api/social/ideas` | any | What could be posted about: up to 8 published website projects no campaign is about yet, and the company holidays of the next 45 days |

- **A new post names its campaign** in its body (`campaignId`). On a saved post that field is ignored, so saving a
  post's text never takes it out of its campaign; `PUT …/posts/{id}/campaign` moves it.
- **`GET /api/social/posts?campaignId=`** narrows the list to one campaign, and a post carries `campaign`
  (`{ id, name }`).
- **What a campaign is about.** A website project (`websiteProjectId`) is public, so anyone in the area reads it. A
  system project (`projectId`) is named only to people who can see that project's domain: to anyone else the campaign
  reads as about nothing in particular, and when they save it the project stays as it was. Only someone who sees the
  project sets, changes or takes it off.

## Project pictures

A Design project's own pictures can be brought into the library by someone who may open that project's files:
- `GET /api/social/assets/project-pictures/{projectId}` (`social:manage`): the JPEG, PNG and WebP pictures among the
  project's files (`{ itemId, title, fileName, sizeBytes, previewUrl, inLibrary }`), and how many `others` it has.
- `POST /api/social/assets/project-pictures/import` (`social:manage`): `{ projectId, itemIds }`, up to 30 at a time.
  Each becomes a library item with source `project`; one already brought in is left alone.

Both read the files **through the project files service itself** (`IPortalContentService`), so the rule of who may open
a project's files lives in one place: someone who can't open them there is refused here the same way (`403`, or `404`
for a project they can't see). Social media's own staff don't see Design, so for them this is the super admins' and
Design's people's tool; the website's pictures are theirs to take ([The library](#the-library)).

## Made with Higgsfield

Many projects have too few pictures for a post, or none in a shape or a light that makes a good one. Higgsfield
(an AI image and video API, docs.higgsfield.ai) makes media **from library pictures**, and what it makes lands in the
library as an item of its own, with source `generated`:

| Kind | What it makes | Presets |
|---|---|---|
| `animate` | A 5 or 10 second video of one picture, the camera moving through it | `push_in`, `orbit` (a quarter turn at most), `pan`, `rise` (a short lift), `gentle_life` (the camera still, only nature moving) |
| `transition` | A 5 or 10 second video from one picture to a second taken from about the same place | `smooth` (one slow camera move), `day_to_night` (ending on the picture's dusk or night relight), `empty_to_furnished` (ending on the room staged) |
| `relight` | The same picture in another light | `golden_hour`, `dusk`, `night`, `overcast`, `rain` |
| `stage` | The same room, lightly furnished | `contemporary`, `warm_minimal`, `classic`, `mediterranean` |

Videos go to Kling 3.0 (`kling-video/v3.0/std/image-to-video`, with `sound: off`) and pictures to Qwen Image 3 Edit
(`alibaba/qwen-image-3/edit`, at 2K, in the shape nearest the picture's); both are settings. Every prompt is built by
`SocialGenerationRules`: what the preset asks, then a fixed line that keeps the architecture exactly as it is, then what
alone may change, then no people, text or logos, and last the person's own note (up to 300 characters).

**The wording** (15 December 2026) follows what the guides for these models publish for architecture and real estate
(Higgsfield's, Kling's, and those for Qwen and Nano Banana edits), gathered in a research report kept outside the repo:
- **Videos** are short and say what is wanted: Kling's guide warns that "do not" sentences raise errors. Their keep line
  is positive ("Match the architecture in the reference picture exactly: its proportions, openings, materials and
  colours stay rigid and unchanged.") and they end "Steady camera, level horizon, straight vertical lines." One slow
  move, close to the picture's own viewpoint: a full orbit or a tall rise shows space the picture never had, where
  buildings warp most, so `orbit` is a quarter turn at most and `rise` a short lift. `gentle_life` keeps the camera
  locked, and is told the architecture doesn't move (never "only the camera moves").
- **Transitions** are truest between two pictures from about the same place. `day_to_night` and `empty_to_furnished`
  lock the camera and let only the light, or only the furniture, change; their end picture is one the library already
  made (a `dusk` or `night` relight, or the room staged), so the model invents little.
- **Edits** (Qwen follows keep and "do not" lists well) also keep the camera angle, framing, crop and landscaping, every
  window in its place, and every part not asked to change. A staged room treats the picture as the source of truth
  (no repainting, flooring, fixtures, or moved windows and doors), names the style's pieces and materials, and sizes
  each piece to the room with contact shadows and clear walkways.

None of it was tried on these two models before it was written: compare each result with its source (lines, windows,
materials) before it goes in a post.

**Your own prompt** (15 December 2026, [business-rules-review.md](business-rules-review.md) S28). Beside the presets,
any recipe can be made from a prompt the person writes: the preset `own` with `prompt` (up to 1,000 characters), and
no note, since the prompt says it all. It takes the preset's place, but Hourline **always adds** its line that keeps the
building (`KeepInMotion` for a video, `KeepTheBuilding` or `KeepTheRoom` for an edit) and its closing line (a video's
steady camera and straight lines, then no people, no text, no logos). The job keeps the exact text it was sent
(`social_generations.prompt`), and a made item is named like any other ("Lobby (relit)").

A prompt is **saved only when someone chooses to**: in the Make window, under a name of up to 80 characters, unique
within its recipe whatever its case (`409 social_prompt_name_taken`). Saved prompts (`social_prompts`) belong to the
company, not to whoever wrote them: everyone in the area sees them, and anyone who makes media (`social:manage`) saves,
changes or deletes any of them. Picking one fills the prompt, which can still be changed before making; a job keeps its
own copy, so changing or deleting a saved prompt changes nothing already made.

Through Proton: the card (`propose_social_media_make`) takes the preset `own` with a prompt the user or Proton writes,
or with `saved_prompt_id`, and shows the prompt in full (a saved one by its name too). A "Plan with Proton" run, where
nobody sees a card, may use a saved prompt but never write its own.

**Decisions** (15 December 2026, [business-rules-review.md](business-rules-review.md) S21 to S26):
- Any picture already in Hourline may be sent: consent was given when it was added.
- Imagined scenes of the company's own designs (a staged room, a render at dusk) are allowed, as visualisations, and
  never captioned as built work.
- The month's spending is capped, at **$50** (`Social:Higgsfield:MonthlyCapUsd`) until a cap is set in the app
  ([Spending and the cap](#spending-and-the-cap)), counted per calendar month in company time: what the month's jobs
  cost, plus the estimates of those still queued or being made, plus the new one. A job past it is refused with
  `422 social_generation_cap_exceeded`, decided under a lock so two at once can't both fit.
- Prices in dollars show only to whoever can make media (`social:manage`), which super admins always hold.
- It is asked for in the library's **Make** window, or through Proton's card `propose_social_media_make` (the `Social`
  family); both show the price and the month first ([Proton](#proton)).
- Anything made with AI carries Instagram's AI label by default ([The AI label](#the-ai-label)).

**How a job runs** (`SocialGenerationRunner`, worker `SocialGenerationWorker`):
1. It is queued with Higgsfield's price for its kind and length (asked once an hour, `POST /estimate/{model}`), and a
   key of its own.
2. The worker sends it with short-lived signed links to the pictures' working copies (`PictureLinkMinutes`), the key as
   `Idempotency-Key` (sent again after a restart, it is the same job, made and charged once) and `Hf-Expires-After`
   (Higgsfield deletes its copies after a day at most). When Higgsfield's queue is full (`429`) it waits as long as
   Higgsfield asks; when it can't be reached, a minute.
3. It asks how the job is going every 10 seconds. Once done, the file is downloaded **over https from
   `ResultHosts` only, following no redirect and sending no key**, held to the library's size limits, and checked by its
   first bytes (an MP4, or a JPEG, PNG or WebP). Only then is it stored and made a library item (`processing`, named
   like "Villa front (animated)", uploaded by whoever asked, with the source's project and credit), which the library's
   worker prepares like any other.
4. Higgsfield's copies of the pictures and of the result are deleted (`DELETE /requests/{id}`).
5. Its cost is its estimate. A job that failed or was refused (`nsfw`) costs nothing. One still unfinished after 30
   minutes is given up on and keeps its estimate as its cost, since Higgsfield may still charge it.
6. Whoever asked is told (`social_generation_done`).

A picture can be sent while it is in the library, a picture (not a video), prepared and still in storage; otherwise
`422 social_generation_source_not_ready`. A made picture can be the source of another job (relight, then animate).
Higgsfield needs the content store (the Handiz system's demo may use it too, with its own key and cap:
[demo.md](demo.md#higgsfield)); while it can't be used, making answers `503 social_generation_unavailable` and the list says `available: false`. A local content
store also needs `Social:Publishing:PublicBaseUrl`, as publishing does, for Higgsfield to download the pictures.

Higgsfield's Console has an **Exclude data from training** switch that is off by default: switch it on.

### The AI label

Since 2 December 2026 Instagram stops recommending realistic AI content that isn't disclosed, and a profile that does it
often. A post's `ai_label` is null by default: Hourline decides, and the label is **on whenever any of its media was made
with Higgsfield**. A person can take it off, or put it on for a picture made with AI outside Hourline:
`PUT /api/social/posts/{id}/ai-label` `{ on }` (`social:manage`; `null` gives the choice back to Hourline). It is a
change like any other: refused once the post has started going out, and a scheduled post changed by someone who doesn't
publish waits for approval again. While it is off on a post with generated media that goes to Instagram, the post
carries the warning "The AI label is off, though a picture was made with AI. Instagram may stop recommending this post,
and the whole profile if it happens often."

When the post goes out, Instagram's container gets `is_ai_generated=true`: a single picture, a reel, a story, and a
carousel's parent (never its items). Facebook's Graph API has no such field, so nothing is sent there. The post's
response carries `aiLabel { on, automatic, setBy, setAt }`, and each of its media `madeFrom`.

### Spending and the cap

What Higgsfield spends is followed in the company area, on the **Higgsfield** page beside Proton's budget, by holders of
`higgsfield_budget:manage` (super admins by default; a money permission the area's admins never get by default).
Making media still needs `social:manage`: the permission only shows the spending and sets the cap.

- **The cap is kept in versions** (`social_generation_caps`: the month it starts from, the amount in dollars, 0 to
  10,000 with at most two decimals, a note of up to 200 characters, who set it and when). Rows are never edited: a change
  applies from this month on, under the same lock as a new job, and a cap below what the month already used holds every
  new job. A month's cap is the newest row starting on or before it, else the server's `MonthlyCapUsd` ($50). Every
  reader of the cap follows it: the Make window, the estimate, Proton's `get_social_library` and its cards, and a "Plan
  with Proton" run's media limit.
- **A job takes from the month it was asked for in** (company time): what it was charged once it ended, or its estimate
  while it is queued or being made. A failed or refused job costs nothing, unless Higgsfield took too long and kept its
  estimate.
- **The page shows** this month against its cap (spent, still being made, used, left, the share used), the jobs still
  being made, the last 12 months with each month's own cap, and where this month went: by kind, by person (with how many
  Proton asked for), by hand or by Proton (in a chat, or in a "Plan with Proton" run), each plan run with its limit,
  and every cap set.
- **It is a company expense:** what this month's ended jobs were charged is the company overview's **AI media** line,
  taken off the net profit and never put on a project ([company.md](company.md#company-overview)).

| Endpoint | Permission | What |
|---|---|---|
| `GET /api/social/generations/budget` | `higgsfield_budget:manage` | `{ month, available, capUsd, configuredCapUsd, cap, spentUsd, makingUsd, usedUsd, remainingUsd, usedPct, jobs, unsuccessful, making, months, byKind, byPerson, bySource, planRuns, caps }`. `bySource` always has `by_hand`, `proton` and `plan_run`; `cap` is null while the server's own cap is in force |
| `POST /api/social/generations/budget/caps` | `higgsfield_budget:manage` | `{ amountUsd, note? }`: `201` with the page as it now stands |

Proton reads it with `get_higgsfield_budget` (people are named with their number of jobs only, never what they spent)
and changes the cap on a typed card, `propose_higgsfield_cap` in the **Money** family, whose amount must be in the
user's own words ([proton.md](proton.md)).

### Generation endpoints

| Endpoint | Permission | What |
|---|---|---|
| `GET /api/social/generations` | any of the area's | The newest 50 jobs, the kinds and presets, the lengths, `available`, `canMake`, and `month { usedUsd, capUsd }` for those who see prices |
| `GET /api/social/generations/estimate?kind=&durationSeconds=` | `social:manage` | `{ usd, month, fits }` |
| `GET /api/social/generations/{id}` | any of the area's | One job. `estimateUsd` and `costUsd` are null for those who don't see prices |
| `POST /api/social/generations` | `social:manage` | `{ kind, sourceAssetId, secondAssetId?, preset, durationSeconds?, note?, prompt? }`: `201` with the queued job. `prompt` goes only with the preset `own`, which takes no note |
| `GET /api/social/prompts?kind=` | any of the area's | The saved prompts, one recipe's or all, by recipe then name: `{ id, kind, name, text, createdBy, createdAt, updatedAt }` |
| `POST /api/social/prompts` | `social:manage` | `{ kind, name, text }`: `201`. `409 social_prompt_name_taken` when the recipe has the name |
| `PUT /api/social/prompts/{id}` | `social:manage` | `{ name, text }`; its recipe stays |
| `DELETE /api/social/prompts/{id}` | `social:manage` | `204`. Media made from it keeps its text |
| `GET /api/social/generations/budget` | `higgsfield_budget:manage` | The spending page ([Spending and the cap](#spending-and-the-cap)) |
| `POST /api/social/generations/budget/caps` | `higgsfield_budget:manage` | `{ amountUsd, note? }`: sets the cap from this month on; `201` with the page |

A library item Higgsfield made has `madeFrom { generationId, kind, preset, source { id, name }, sourceThumbnailUrl, byProton }`.

### Configuration (`Social:Higgsfield`)

| Setting | Default | Notes |
|---|---|---|
| `Enabled` | `false` | Off until the key is set |
| `KeyId`, `KeySecret` | | **Secret.** The API key from Higgsfield's Console: user secrets locally, `Social__Higgsfield__KeyId` and `Social__Higgsfield__KeySecret` on the server. Sent only in the `Authorization` header, never stored or logged |
| `BaseUrl` | `https://api.higgsfield.ai` | |
| `TimeoutSeconds` | `30` | How long one call may take |
| `MonthlyCapUsd` | `50` | The most spent in a calendar month, until a cap is set in the app |
| `WorkerEnabled` | `true` | The integration tests switch it off and run it by hand |
| `VideoModel`, `EditModel` | Kling 3.0, Qwen Image 3 Edit | The models each kind is sent to |
| `ResultHosts` | `higgsfield.ai` | The hosts (and their sub-domains) a made file may be downloaded from |
| `ExpiresAfterSeconds` | `86400` | When Higgsfield deletes a job's files at the latest (at least 3600) |
| `PictureLinkMinutes` | `60` | How long Higgsfield has to download a picture |

## Proton

Proton reads the area, opens its pages, makes **drafts** through cards, and, when it is asked to schedule, **schedules
posts at once, with a notice instead of a card** ([Scheduling with a notice](#scheduling-with-a-notice)). It never
sends a post out on the spot.

**Reading** (each only for someone who sees the area and may call the endpoint behind it):

| Tool | What |
|---|---|
| `get_social_overview` | The connected accounts and whether they can be published to, the campaigns with their posts counted, the website projects nobody planned posts for yet, the holidays coming up, the closing line |
| `get_social_posts` | Posts by status, campaign, words in their text or platform, or a span of days as the calendar shows it, with the holidays |
| `get_social_post` | One post in full: its text, each place with its status and what went wrong, its pictures, what stops it going out |
| `get_social_library` | The library's pictures: names, source, size, whether a post uses them, when they go |
| `get_social_campaign` | A campaign's brief and its posts in order |
| `get_social_material` | A published website project's own description, concept and pictures: the material to plan its posts from |
| `get_social_ads` / `get_social_ad` | The ads' spend and results over a span; one ad in full: budget, audience, each day, Meta's reason when it failed, and what can be done with it now (`social_ads:manage`) |
| `get_social_leads` / `get_social_lead` | The people who filled in the ad forms; one in full with its note (`social_leads:view`) |
| `get_social_enquiries` / `get_social_enquiry` | The website's contact form messages; one whole, with the day it is deleted unless linked to a client (`social_enquiries:view`) |
| `get_social_post_figures` | One post's figures place by place, as its Analytics window shows them: the latest reading, what its kind adds, how it stands against its format, and its reach at days 1, 3, 7 and 28 beside their usual (`social_analytics:view`) |
| `get_social_metric_checks` | Which figures the platforms give Hourline, as of the last check; it never asks them (`social_analytics:view`) |
| `get_social_plan_run` | A "Plan with Proton" run, the one going on or just ended by default: where it stands and what it scheduled per campaign |
| `look_at_social_pictures` | Shows the model up to 4 library pictures (their working copy, at most 1568 px), or videos as 6 pictures taken through each (`ProtonVideoFrames`, no sound; a working copy over `Proton:Files:MaxBytes` is left out), to say what they show, write their descriptions and check what Higgsfield made against its source. Heavy. It sends them to the model provider, so it runs only while the company's "Let Proton read project files" switch is on |

**Pages** it opens: `social_calendar`, `social_posts`, `social_library`, `social_campaigns`, `social_accounts`.

**Cards** (the `Social` family, `Proton:Actions:Social`, off until switched on; all strong, two steps to confirm, and
only on a turn the user typed):

| Card | Endpoint | What |
|---|---|---|
| `propose_social_post` | `SocialPosts.Create`, `SocialPosts.Update` | Saves a draft, or changes one: its text, pictures with their descriptions, places with their own text, the time asked for |
| `propose_social_campaign` | `SocialCampaigns.Create` | A campaign and 1 to 12 draft posts, saved together |
| `propose_social_submit` | `SocialPosts.Submit` | Sends a draft for approval |
| `propose_social_campaign_change` | `SocialCampaigns.Update`, `SocialCampaigns.SetPostCampaign` | A campaign's name, brief and what it is about, or which campaign a post is in; its posts are not touched |
| `propose_social_library_item` | `SocialAssets.Update` | A library item's name, note and credit |
| `propose_social_media_make` | `SocialGenerations.Create` | Asks Higgsfield to make media from library pictures (`social:manage`): the card shows the recipe, the pictures, the price and the month's spending, and names the price to check. One past the month's cap is refused before the card. The job is marked `byProton` and made in the background like one asked for by hand. With the preset `own` it takes a prompt the user or Proton writes, or a saved one (`saved_prompt_id`), and the card shows it in full |
| `propose_social_contact_status` | `SocialEnquiries.Update`, `SocialLeads.Update` | How a lead or an enquiry was handled (contacted, became a client with the client linked, not interested, back to new) and its note; a lead needs `social_leads:view` on top, which the area's admins don't hold by default |
| `propose_delete_social_item` | `SocialCampaigns.Delete`, `SocialPosts.Delete`, `SocialAssets.Delete` | The `Deletes` family: a campaign (its posts stay), a **draft** post (one past that is refused on the card) or a library item no post uses; each named on its card and confirmed strongly |
| `propose_social_ad_step` | `SocialAds.Pause`, `.Resume`, `.Stop`, `.Retry` | The `Money` family (`social_ads:manage` is a money permission): pauses, resumes, stops or retries an ad, its card naming the ad, its budget and what it spent so far. The service gives no remaining budget, so the card shows none |

Proton still never approves, schedules (other than with a notice, below), sends, retries, returns or takes back a post,
never boosts for leads and never sets the ads' spending caps: those wait for the owner's decision and stay on the pages.
Higgsfield's monthly cap is different: it is a company matter, changed on a typed `Money` card for holders of
`higgsfield_budget:manage` ([Spending and the cap](#spending-and-the-cap)).

**Scheduling tools** (the same `Social` family and switch; only on a turn the user typed; they run at once):

| Tool | Endpoint | What |
|---|---|---|
| `schedule_social_posts` | `SocialPosts.ScheduleWithNotice` | Gives 1 to 12 posts that exist their time |
| `schedule_social_campaign` | `SocialCampaigns.CreateScheduled`, `SocialCampaigns.AddScheduled` | Opens a campaign and schedules its 1 to 12 posts, or adds scheduled posts to a campaign that exists (`campaign_id`) |

- **These are the only two actions of Proton's that run with no card** (`IProtonActionTool.RunsAtOnce`, pinned by
  `ProtonToolCatalogTests`). Everything else about an action still holds: the request has to be typed (never spoken, a
  click or a suggested reply), the family has to be on, the endpoint's permission is checked, the hourly cap counts
  it, and it is kept in `proton_actions` as carried out, with who asked. What a card would have confirmed, the notice
  and the head start replace.
- **The risk this takes on, plainly:** Proton acts on text it reads. A line hidden in a file, a page or a message
  could steer what it schedules, and no person confirms it first. `Proton/Prompts/social.md` tells it to schedule only
  what the user asked for in their own words; the head start, the notice and the cap are what limit the harm.
- **More posts for a campaign that exists:** Proton first reads the campaign and the posts of the last two months
  (`get_social_posts` with `from` and `to`, which takes 62 days), and the figures if it has them, so the new posts show
  something new or repeat the kind that did well, never the same text or pictures.
- **Pictures on a card** name a library item, a published website picture, or a file of a Design project. The last two
  are brought into the library when the card is confirmed (`EnsureInLibraryAsync`), through the same services and
  access rules as a person's own import, before anything of the plan is saved.
- **A draft made by Proton** is marked (`byProton`), and so is its campaign.
- **Planning a project's posts** is the chat itself: Proton reads the project (`get_social_material`, or the project
  files tools for someone who sees Design), looks at pictures when it may, and proposes one campaign. `Proton/Prompts/social.md`
  tells it how: a few posts spread over days or weeks, each showing something different, nothing the project's own text
  and pictures don't support, a description for every picture, and what a person should check in a picture.
- **Not built:** turning a PDF's pages into pictures (it needs a new dependency, `PDFtoImage`), the pictures inside a
  PowerPoint or Word file, and tags Proton keeps on library items.

## Planning with Proton

"Plan with Proton" on the Calendar: a person picks 1 to 10 campaigns and a period, and Proton plans and schedules each
campaign's posts across it **in the background**, one campaign after another. The posts are scheduled exactly as when
someone asks in the chat ([Scheduling with a notice](#scheduling-with-a-notice)): nothing is published by the run, the
area's admins and the super admins are told, and they can move the posts back to drafts.

- **Who:** holders of `social:publish` **and** `proton:use` (super admins; a social media admin once given
  `social:publish`). The estimate's and the run's dollars show only to holders of `proton_budget:manage`; everyone else
  gets `usd: null`. Proton's `Social` family must be on (`Proton:Actions:Social`), or starting is refused with
  `422 proton_actions_off`.
- **The choice:** 1 to 10 distinct campaigns that exist and aren't deleted, planned in the order given; a period from
  tomorrow (UTC day) at the earliest, at most 31 days, both counted. Field errors come back as `400 validation_failed`
  on `campaignIds`, `from` or `to`.
- **One run at a time for the company:** a second start while one is queued or running is `409 social_plan_busy`.
- **Questions and budget:** each campaign is one Proton question, asked as the person who started the run. Starting is
  refused when Proton's monthly budget is used (`422 proton_budget_used`) or when the person has fewer questions left
  than campaigns (`422 proton_allowance_used`). As in the chat, a question counts against the allowance only when
  Proton used a tool, and its cost is recorded in `proton_usage` like any question. If the budget or the allowance runs
  out during a run, that campaign and the rest end `failed` with the reason, and the run ends `failed`.
- **How each campaign is planned:** a fresh conversation with a request the server writes (the campaign's name and id,
  the period, and what to read first: the campaign, its material and files, the last two months' posts and figures),
  under the chat's own prompt, which includes `Proton/Prompts/social-planning.md`. Proton schedules with
  `schedule_social_campaign` and the campaign's id, and ends with a short summary, kept on the campaign's row (up to
  2,000 characters). The conversation is not saved among the person's chats. Each campaign has its own limits,
  wider than a chat question's: `Proton:SocialPlanning` ([proton.md](proton.md#planning-runs)).
- **Before each campaign** the person who started the run must still be active and hold `social:publish` and
  `proton:use`; if not, that campaign and the rest fail and the run ends `failed`. A campaign deleted meanwhile fails
  on its own and the run goes on.
- **Posts scheduled** are counted from the posts themselves: Proton's, made by the starter in the campaign while it was
  being planned, and still scheduled.
- **Stopping:** `POST …/{id}/stop` cancels the campaign being planned (it ends `skipped`, keeping the posts already
  scheduled) and skips the rest; the run ends `stopped`. Stopping a run that ended changes nothing.
- **How a run ends:** `done` when every campaign was planned, `failed` when any failed or was skipped by a failure,
  `stopped` when stopped. Its starter is told (`social_plan_done`, [Notifications](#notifications)).
- **A restart:** a run the API was planning when it stopped can't be carried on (its conversation is lost, and
  planning the campaign again could schedule its posts twice). At start-up it ends `failed`: the campaign being planned
  fails and the rest are skipped, with "Stopped when the server restarted.", and its starter is told. Queued runs
  wait and are planned as usual.
- **The worker:** `Jobs/SocialPlanWorker` takes the oldest queued run, woken when one is started and looking every
  minute anyway. The API runs as one process; the run's state changes are conditional updates, so a stop and the
  worker can't both end a campaign. `Proton:SocialPlanning:WorkerEnabled` is off in tests, which call the runner.
- **The estimate:** the median cost of the last 20 planned campaigns (with a cost), times the campaigns chosen; with
  fewer than 3 such campaigns it is `Proton:SocialPlanning:FallbackUsdPerCampaign` (0.12 USD) each and `basedOnRuns`
  is 0. With `withMedia=true` the questions and the cost are doubled. `mediaLeftUsd` is what is left of the month's
  Higgsfield cap, the most a run may be given; `null` while Higgsfield can't be used.
- **Money for media** (decided 15 December 2026, business-rules-review S26): `mediaLimitUsd` on the start request, 0 by
  default, is what Proton may spend having Higgsfield make media for the run's campaigns, at most what is left of the
  month's cap (`400 validation_failed` on `mediaLimitUsd` beyond it, and `503 social_generation_unavailable` while
  Higgsfield isn't set up). Above 0, each campaign is two questions, and starting needs room for both:
  1. **Making:** Proton reads the campaign, its material and the library, and has Higgsfield make only what the posts
     lack, with the run-only tool `make_social_media` (no card; refused anywhere else; presets and saved prompts only,
     never a prompt of its own). Each job is held to what is left
     of the run's money and to the month's cap, under the cap's lock (`422 social_generation_run_limit`,
     `social_generation_cap_exceeded`), is marked `byProton`, and records its run (`social_generations.plan_run_id`).
     Nothing is scheduled in this step.
  2. **Waiting**, outside the model: up to `Proton:SocialPlanning:MediaWaitSeconds` (600), looking every
     `MediaCheckSeconds` (10), until the campaign's jobs are made. Stopping the run ends the wait.
  3. **Planning,** as without media, told which library items were made for the campaign (to use where they fit, with
     the AI label on by default) and which weren't ready (not to be used).

  A failed making step leaves the plan to the pictures there are; a used-up Proton budget or allowance ends the run as
  ever. The run's `mediaLimitUsd` and `mediaSpentUsd` (charged, or estimated while being made) show on it.
- **Not for Proton itself:** the chat can't start or stop a run (`ProtonCoverage`: `Open`): a person starts one after
  seeing what it takes. It reads a run with `get_social_plan_run` (15 Dec 2026), and the posts it scheduled with the
  usual tools.

| Endpoint | | |
|---|---|---|
| `GET /api/social/plan-runs/estimate?campaignIds=1&campaignIds=2&withMedia=true` | `{campaigns, questions, questionsLeft, usd \| null, basedOnRuns, mediaLeftUsd \| null}` | global rate limit; calls no model |
| `POST /api/social/plan-runs` | `{campaignIds, from, to, mediaLimitUsd}` → `201` the run | rate policy `proton` |
| `GET /api/social/plan-runs/current` | the latest run while it is queued or running, or within 12 hours after it ended; `204` otherwise | |
| `GET /api/social/plan-runs/{id}` | the run | |
| `POST /api/social/plan-runs/{id}/stop` | the run, stopped | |

All five need `social:publish`, `social:manage` (Proton schedules with the drafting tools) and `proton:use`. A run: `{id, status, from, to, startedBy: {id, name}, createdAt,
startedAt, finishedAt, postsScheduled, usd | null, mediaLimitUsd, mediaSpentUsd, campaigns: [{campaignId, name, status, postsScheduled, error,
summary}]}`; `status` is `queued`, `running`, `done`, `failed` or `stopped`, a campaign's `queued`, `running`, `done`,
`failed` or `skipped`.

**Where the planning guidance comes from.** `Proton/Prompts/social-planning.md` is written in our own words for an
architecture practice. Its ideas were adapted, not copied, from: coreyhaines31/marketingskills (MIT); Anthropic's
knowledge-work-plugins, the content-creation and social-content-engine skills (Apache-2.0); the Hermes Agent
social-media-content-calendar skill (MIT); and sergebulaev/instagram-skills (MIT, ideas only).

## Publishing

`SocialPublishJob` looks every 30 seconds, and at once when a post is sent, and runs `SocialPublisher.RunAsync`. It
does nothing while Meta isn't set up or the content store can't be reached.

**Posting twice is the mistake that can't be taken back**, so:
1. **A target is claimed before it is sent** (one conditional update from `pending` to `publishing`), so two runs never
   send the same one.
2. **Each step the platform answers is saved at once** (`social_post_targets.progress`): Facebook's id of each picture
   it took, Instagram's container of each carousel item and of the post. A new try carries on from what is saved and
   never repeats a step that was answered.
3. **Before the one step that makes the post visible, that fact is saved first.** If no answer comes back to that step
   (a timeout, a restart), the target is never sent again on its own:
   - **Instagram** is asked what became of the container: `PUBLISHED` settles it as out; `FINISHED` means it never went
     out, so the step is sent again later.
   - **Facebook** can't say, so the target becomes `unknown` with a note asking someone to look at the Page.
     `POST …/targets/{id}/resolve` then says which: out (`published`), or not (`failed`, which can be sent again).

**The steps:**

| Target | What is sent |
|---|---|
| Facebook post, one picture | The picture, published with the text as its caption (one step) |
| Facebook post, several pictures | Each picture unpublished, then one post that attaches them in order |
| Facebook post, text only | The post |
| Facebook story | The picture unpublished, then the story made from it |
| Instagram post, one picture | A container with the caption, then its publication |
| Instagram post, several pictures | A container per picture (carousel items), the carousel's container with the caption, then its publication |
| Instagram story | A story container, then its publication |
| Facebook reel, Facebook video story | An upload opened, the video's file fetched by Facebook from its link, then the reel (with the text) or the story published. Each step is saved |
| Instagram reel, Instagram video story | A container with the video's link (a reel with the text, its cover's moment, and shown among the posts too), then its publication |

- **The platforms download each picture** from a signed link to the content store that works for
  `Social:Publishing:MediaLinkMinutes` (60). Nothing is made public. The local store's links start with `/`, so
  sending from a development machine needs `Social:Publishing:PublicBaseUrl` (a tunnel's address) and fails with a note
  saying so without it.
- **A video is never made here.** A target whose video's file isn't ready waits a minute at a time, up to 30 times,
  with the note "The video is being made ready", while the library's worker makes it. One whose file couldn't be made
  fails with a note to save its cut again.
- **Facebook fetches a video's file in one call** that lasts as long as the download, so that call alone may take
  `Social:Meta:UploadTimeoutSeconds` (180). The file's link goes to Facebook's own upload address, written in the
  code: the Page's token is never sent to an address read from an answer.
- **The Page's own token**, which Facebook's publishing calls need, is asked for once per run and never kept.
- **Instagram's allowance** is read before each Instagram target. When it is used up, the target waits an hour.
- **Instagram prepares a container before it can be published.** While it says `IN_PROGRESS` the target waits a minute,
  up to 10 times; `ERROR` or `EXPIRED` fails the target, and a new try starts from the pictures again.
- **After it is out**, the post's address is read for the link shown in Hourline. Failing to read it never undoes a
  post that is out.

**When it goes wrong:**

| What happened | What Hourline does |
|---|---|
| The platform refused it (a `4xx` with its reason) | The target is `failed` with what the platform said. Nothing is retried on its own |
| The platform couldn't be reached, before the last step | Tried again after 1, 5 and 15 minutes, `Social:Publishing:MaxAttempts` (3) times in all, then `failed` |
| No answer to the last step | As in 3 above: Instagram is asked, Facebook becomes `unknown` |
| The API restarted mid-way | A target left `publishing` for `Social:Publishing:StaleAfterMinutes` (10) is picked up: carried on from what was saved, or settled as in 3 when its last step had been sent |
| A picture's files are gone, or a fault of ours | The target is `failed` with a note; it is never left to fail the same way for ever |
| The API was down over a scheduled post's time | Found more than `Social:Publishing:LateAfterMinutes` (60) late, it isn't sent: its targets are `missed` |

Each target fails or succeeds on its own: one platform refusing never stops the other. `POST …/{id}/retry` sends the
`failed` and `missed` targets again and leaves the ones that are out alone. When a post's last target finishes, its
people are told how it went ([Notifications](#notifications)).

### Post endpoints

All under `/api/social/posts`. Reading needs any of the three permissions, writing a post `social:manage`, and sending
one `social:publish`. The calendar's two endpoints are under [The calendar](#the-calendar).

| Endpoint | Permission | What |
|---|---|---|
| `GET ?status=&campaignId=&search=&platform=&from=&to=&page=&pageSize=` | any | A page, most recently changed first (30 by default, at most 100). `from` and `to` are days that bound when a post goes or went out. With `canManage`, `canPublish` and `linksExpireAt`. `search` finds words in the post's text or a place's own text (at most 100 characters); `platform` keeps the posts that go to `facebook` or `instagram` |
| `GET /options` | any | What the composer offers: `configured`, the `accounts` with their `placements`, the platforms' `limits` and the `pillars` in use |
| `GET /{id}` | any | The post in full |
| `POST` | `social:manage` | `{ caption, pillar, media: [{ assetId, altText }], targets: [{ accountId, placement, caption }] }`. Answers `201` with the post |
| `PUT /{id}` | `social:manage` | The same body, whole each time. Pictures and targets that stay keep what they had. A scheduled post changed by someone who doesn't publish goes back to await approval |
| `DELETE /{id}` | `social:manage` | Removes a draft, a failed post or one awaiting approval |
| `POST /{id}/submit` | `social:manage` | `{ scheduledAt }` (optional: the time asked for). Sends it for approval |
| `POST /{id}/withdraw` | `social:manage` | Moves a waiting or scheduled post back to drafts |
| `POST /{id}/schedule` | `social:publish` | `{ scheduledAt }`. Sets its time, or gives a scheduled post another |
| `POST /{id}/return` | `social:publish` | `{ note }` (optional). Sends a waiting post back to its writer |
| `POST /{id}/publish` | `social:publish` | Sends it now, once it passes the checks. `503 social_not_configured` until Meta is set up |
| `POST /{id}/retry` | `social:publish` | Sends its failed targets again |
| `POST /{id}/targets/{targetId}/resolve` | `social:publish` | `{ published }`: says what became of an `unknown` target |
| `PUT /{id}/media/{mediaId}/video`, `DELETE …/video` | `social:manage` | A video's cut ([Video](#video)) |

A post is `{ id, status, caption, pillar, scheduledAt, publishedAt, media, targets, problems, warnings, canEdit,
canPublish, canRetry, canDelete, canSubmit, canSchedule, canReturn, canWithdraw, byProton, createdBy, createdAt,
updatedAt, submittedBy, submittedAt, approvedBy, approvedAt, linksExpireAt }`. The `can…` fields say what the caller
may do with it now, so no client works that out from the status.
- A picture is `{ id, assetId, kind, name, width, height, altText, available, thumbnailUrl, workingUrl, feed, vertical,
  feedRender, verticalRender, durationSeconds, video }`; `available` is false once its files have left storage. For a
  video the four fitting fields are null and `video` says how it goes out.
- A target is `{ id, accountId, platform, accountName, placement, caption, status, permalink, errorMessage,
  publishedAt }`, with a status of `pending`, `publishing`, `published`, `failed`, `unknown` or `missed` (a scheduled
  post found too late to send).

### Configuration (`Social:Publishing`)

| Setting | Default | Notes |
|---|---|---|
| `Enabled` | `true` | The publishing job. The integration tests switch it off and run the publisher by hand |
| `PublicBaseUrl` | empty | The API's address as the internet sees it, used only when the content store's links start with `/` (the local store). Empty in production, where R2's links are whole |
| `MediaLinkMinutes` | `60` | How long a platform has to download a picture (5 to 1440) |
| `MaxAttempts` | `3` | Tries when the platform can't be reached (1 to 10) |
| `StaleAfterMinutes` | `10` | When a target left `publishing` counts as cut off (2 to 240) |
| `LateAfterMinutes` | `60` | How long after its time a scheduled post is still sent; found later, it is missed (5 to 1440) |
| `ConnectionCheckEnabled` | `true` | The daily look at the connection. The integration tests switch it off and run it by hand |
| `InstagramPictures` | `10` | The most pictures in an Instagram post. Meta's pages say 10 in places and 20 in others (2 to 20) |
| `FacebookReelSeconds` | `90` | The longest reel sent to Facebook. Its developer pages say 90 seconds; the first real reels settle it (15 to 900) |
| `NoticeLeadMinutes` | `30` | How far ahead a post scheduled with a notice has to be, so whoever is told can still move it back (1 to 1440) |
| `NoticePostsPerDay` | `50` | How many posts one person schedules with a notice in a company day (1 to 500) |

## The permission letter

A letter that asks a client whether their project may be shown on the company's social media. It is a courtesy the
company may send: **nothing in Hourline waits for its answer**, no post is held because of it, and nothing of it is
kept.

| Endpoint | Permission | What |
|---|---|---|
| `POST /api/social/permission-letter/pdf` | `social:manage` | The letter as a PDF, named after the project (`permission-to-share-villa-rizk.pdf`). Rate limited as an export |
| `POST /api/social/permission-letter/send` | `social:manage` | `{ letter, to, message }`: emails the letter to the client with the PDF attached, and answers `204`. Rate limited as an email. `503 email_delivery_failed` when it can't be sent |

- **The letter** is `{ clientName, projectTitle, whatIsShared, platforms, credit, replyBy }`. Everything on it is typed
  by whoever writes it: nothing is read from the company's clients or projects, so social media's own staff, who see
  neither, can still write one.
- **What it says** (`SocialPermissionLetterRules`, pure; the same words in the PDF and the email): that the company
  would like to show the project on its Facebook page, its Instagram account or both; what would be shared; how the
  client would be named, or that they wouldn't be; the day an answer is hoped for by, if one was given; and that the
  client may say no, or change their mind later and have the posts taken down. The PDF ends with three answers to tick
  and a place to sign.
- **The PDF** carries the company's letterhead, like every document ([documents.md](documents.md)).
- **Not built:** the letter isn't noted on a project's activity, because it names no project of the system.

## Analytics

How the company's posts and accounts do, as Facebook and Instagram report it. Hourline reads the figures into its own
tables once a day, so the Analytics page and Proton answer from Hourline and never wait on a platform. Everything here
needs **`social_analytics:view`**, which social media's own staff and super admins hold by default.

**Reading** (`SocialInsightsReader`, run by `SocialInsightsJob` once a day, the first twenty minutes after start-up):
- **Each connected account**: its followers, and its reach and views of the last day where the platform gives them
  (`social_account_metrics`). Facebook's reach is its "viewers" (`page_total_media_view_unique`) and its views
  `page_media_view`; Instagram's are `reach` and `views`. With them, where given: interactions, follows gained and
  unfollows of the day; on Instagram the accounts engaged and taps on the profile's links; on the Page its page views,
  video views, and its viewers of the last 7 and 28 days (`reach_7d`, `reach_28d`), which are Meta's own count of
  people and never the days added up.
- **How Instagram splits the account's day** (`social_account_breakdowns`): views and reach by kind of content
  (`media_product_type`) and by followers or not (`follow_type`), and interactions by kind of content. Keys are
  Instagram's own. Reading again the same day replaces the day's rows. The Page's day isn't split.
- **Who the audience is, once a week** (`social_audience_snapshots`): Instagram's followers, the people who engaged
  and the people reached, each by country, city and age with gender (keyed `25-34.F`); the Page's followers by country
  and city. The platforms describe the month so far and keep no history, so each snapshot is kept, and the next is
  taken 7 days after the last (`SocialAnalyticsRules.AudienceDue`). When a platform gives nothing (under 100 followers,
  or the permission missing) nothing is kept and the next reading asks again.
- **Each item that went out in the last `Social:Analytics:ReadDays` (90)** (`social_post_metrics`): reach, views,
  likes (Facebook's reactions), comments, shares and saves, and what its kind adds: an Instagram post's reposts,
  profile visits and follows; a reel's average and total watch time (milliseconds) and skip rate; a story's replies,
  link clicks and how people moved through it (forward, back, exit, next story); a Page post's clicks and a Page
  reel's plays and watch time. An **item** (`social_published_items`) is something that
  went out on an account. Every place of a Hourline post the platform gave an id for becomes one at the next reading;
  the table can also hold what was published outside Hourline, which nothing adds yet.
- **Each reading knows its post's age** (`age_days`, whole company days since it went out), so posts can be compared
  at the same age, and is `settled` from 28 days on, when figures hardly move.
- **One reading a day.** The figures are the platforms' running totals, so a day's row is where a post stood by then;
  reading again the same day replaces that day's row. A figure the platform didn't give is null, never zero.
- **A post the platform no longer answers for** (removed there, or a story past the day its figures last) is passed
  over. **A platform that can't be reached** stops the run; what was read until then is kept.
- **Meta renames and retires insight metrics between versions.** `MetaGraphClient` asks for a post's own counts (which
  are stable) and its insights separately, and treats a refused insights call as "no such figure". When Meta refuses
  several figures asked together because it doesn't know one of them (its error 100), each is asked alone, so one
  retired name never costs the others. Facebook's "impressions" names were retired in 2025: a Page post's reach is
  asked as `post_total_media_view_unique` and its views as `post_media_view`.
- **Read, not shown yet.** The wider figures, the splits and the audience are stored for the Analytics workspace to
  come; the endpoints below still answer with reach, views and interactions only.
- **Not read yet:** followers online by hour (`social_follower_hours`), stories every hour (a story's figures last a
  day, so most of a story's are still lost between daily readings), paid and follower splits of a post, and items
  published outside Hourline.
- **Reading figures needs two permissions publishing doesn't:** `read_insights` for the Page and
  `instagram_manage_insights` for Instagram. Without them only likes and comments come back; the connection check
  says so ([The connection](#the-connection)).

| Endpoint (under `/api/social/analytics`) | What |
|---|---|
| `GET ?from=&to=` | A span of company days, both included (the last 30 when left out, 366 at most): `accounts` (followers at the end, how they moved, the span's reach, a point for each day read), `totals` by platform (posts, reach, views, interactions), `posts` (each place that went out, with its latest figures) and `top` (the 5 people did most with). With `configured` and `lastReadAt` |
| `GET /overview?from=&to=&platform=` | The Overview tab: each account over the span beside the span of the same length before it (followers, reach with its `reachKind`, views, interactions, interaction rate with its sample and confidence, posts out, each as `{ value, previous, change, changePercent }`), a row for each day (`followers`, `netFollowers`, `reach`, `views`, `posts`), and the `best` and `weakest` post. With `stale` when the figures were read more than two days ago |
| `GET /content?from=&to=&platform=` | The Content tab: `formats` and `pillars` compared platform by platform (posts, median reach, median views, interaction rate, `sample`, `confidence`), and `posts`: each place that went out as a card with its format, age, figures, interaction rate, `standing` and `againstUsual` |
| `GET /audience?from=&to=&platform=` | The Audience tab: each account's latest weekly snapshot (countries, cities, ages by gender for followers, reached and engaged) and, over the span, followers against non-followers ("Audience and publishing times") |
| `GET /publishing?from=&to=&platform=` | The Publishing tab: the blocks of hours the year's posts went out in with how they did against their usual, the recommended `windows`, and the span's consistency ("Audience and publishing times") |
| `GET /posts/{postId}` | One post's places that went out: where each stands now and each day's reading, and for each its format, age, standing, what its kind adds (`detail`: reposts, profile visits, watch time, a story's moves, ...) and its `curve` at days 1, 3, 7 and 28 beside the usual of its format |
| `POST /refresh` | Reads the figures now and answers `{ read, lastReadAt }`. Refused (`422 social_figures_just_read`) when they were read in the last five minutes: the platforms' own figures don't move faster, and their limits are shared with publishing |

### Reading the figures

The Overview and Content tabs and Proton's tools answer from one service (`SocialAnalyticsWorkspaceService`), by pure
rules (`Business/Social/SocialInsightRules.cs`). The client and Proton show these figures and work none out.

- **Missing is not zero.** A figure a platform didn't give, or a day nothing was read on, is null all the way to the
  page. Medians and sums skip nulls; a sum of nothing is null.
- **Reach is never added up.** It counts people, who overlap between posts, days and platforms.
  - An account's reach over a span is the platform's own count when it gives one for exactly that length (the Page's
    7 and 28 days, `reachKind: period`); otherwise the average of the days read (`daily_average`), and the page says so.
    The span before is read the same way.
  - Across posts it is the **median** reach, never a sum. Views and interactions are counts of events and are added.
  - Facebook and Instagram are never added together: every figure is by account.
- **Interactions** are likes (Facebook's reactions), comments, shares and saves. The **interaction rate** is
  interactions for every hundred people reached, post by post: Hourline's own figure. A post with no reach has none.
- **Posts are compared at the same age.** A post's reach is set against the median reach of posts like it (the same
  account and format, out in the last 365 days, never boosted, never itself) **at its age**: each of them as it stood
  on its last reading at or before that age. One that hasn't lived that long says nothing, except that a settled post
  (28 days) is old enough for any age. `againstUsual` is the ratio (1.8 is 1.8 times the usual).
- **Standing:** `settling` under 2 days (never ranked or compared); `unknown` with fewer than 5 posts like it or no
  reach; `above` from 1.25 times the usual, `below` to 0.8, `usual` between.
- **Sample sizes.** Every comparison carries how many posts stand behind it: fewer than 5 is `not_enough` (not a
  finding), 5 to 14 `early_signal`, 15 or more `reliable`. Format and pillar medians stand on posts that were read,
  are at least 2 days out and were never boosted.
- **Boosted posts** (ones a campaign on the ad account ran) carry `boosted`: their reach includes paid, so they are
  left out of every median and have no standing.
- **Best and weakest** are the posts furthest above and below their usual. While too few posts say what usual is,
  the interaction rate decides instead.
- **The span before** is the same number of days ending the day before the span. Its posts' figures are their
  latest, so an older span's posts have had longer to gather them: the page shows the change, Proton is told not to
  read a cause into it.

### Audience and publishing times

The Audience and Publishing tabs answer from `SocialAudienceService`, by the pure rules in
`Business/Social/SocialAudienceRules.cs` and `SocialPublishingRules.cs`.

- **Audience** (`GET /api/social/analytics/audience`): each account's **latest weekly snapshot** taken on or before
  the span's last day, for followers, the people reached and the people who engaged (Facebook gives followers by
  country and city only).
  - Countries and cities are the ten largest, each with its **share of the parts the platform listed**. The platforms
    list their top places, never everyone, so a share is not a share of all followers, and the page says so.
  - Ages come as bands split into women, men and unknown, from the platform's `age.gender` parts.
  - The platforms describe an audience only from **100 followers** (`followersNeeded`). Before the first snapshot
    `snapshotDay` is null and `groups` is empty; `nextSnapshotDay` is seven days after the last.
- **Discovery** (Instagram): followers against non-followers over the span, from the daily splits. Reach is the
  **average day** of each (never a total); views are added up; `nonFollowerShare` is the non-followers' part of the
  two. Views by kind of content use Instagram's own names (`REEL`, `POST`, `STORY`, ...). Null when nothing was read.
- **Publishing** (`GET /api/social/analytics/publishing`):
  - **Blocks.** Everything that went out in the 365 days to the span's end is put in its weekday and its block of
    3 hours, company time (an hour each would leave almost every cell too thin). A block's figure is the **median
    `againstUsual`** of its posts: reach against the usual for the format at the same age, so a block isn't praised
    for the formats that happened to go out in it. Boosted posts and posts out under 2 days count in `posts`, not
    in `sample`.
  - **Windows** are up to three blocks with at least an early signal (5 posts compared) whose middle post did no
    worse than usual, best first. None means not enough posts yet; nothing is recommended in their place.
  - **Consistency** covers the span asked for: posts, posts a week (posts × 7 ÷ days), the longest gap between two
    posting days, and each Monday-to-Sunday week's posts beside how followers moved (null unless they were read
    before and during the week). The two are set side by side; neither the page nor Proton reads one as the cause
    of the other.
- **Not there yet:** when followers are online. Instagram's hourly figure isn't read until the time zone of its hours
  can be checked against the real account, so the Publishing tab stands on the company's own posts alone.

### Findings

`GET /api/social/analytics/findings` gives up to five findings over a span, by the pure rules in
`Business/Social/SocialFindingRules.cs`. `SocialFindingsService` hands the rules the Overview, Content and Publishing
answers of the same span, so a finding can't disagree with the tab it points at, and no model is called. Each finding
has a kind, a code, the platform, three lines written on the server (what happened, why it matters, what to do), the
figures it stands on already in words, the posts behind it with their confidence (null when it stands on the
account's days), and an action (`open_content`, `open_publishing`, `plan_posts`, `open_post`, `boost_post`, the last
two with the post).

- **Tone:** each finding is `good` (`reach_up`, `format_leads`), `try` (`worth_boosting`, `best_window`) or `look`
  (the rest), and the page groups them as Going well, Try this and Needs a look.
- **Bars:** two figures to draw side by side, the finding's own first: this span against the one before, the leading
  format against the trailing one, a post against its usual at the same age, the best window against the usual (1).
  The silent span and the long gap have none.
- **Times, not percentages:** a reach that grew to twice its span before or more is said in times ("16 times what it
  was"), since "up 1500%" from a small start reads like a mistake. The percentage stays among its figures.

| Kind | Code | Speaks when |
|---|---|---|
| Trend | `reach_up`, `reach_down` | An account's reach was read in both spans and moved 20% or more |
| Strategy | `format_leads` | Two formats on a platform each have at least an early signal (5 posts compared) and the middle post of one reaches 1.25 times the other's or more. It carries the weaker confidence of the two |
| Underperformance | `post_below` | The span's weakest post reached 0.8 of its usual or less |
| Boost | `worth_boosting` | The span's best post reached 1.25 times its usual or more, went out in the last 30 days, isn't a story and hasn't been boosted |
| Schedule | `best_window`, `nothing_out`, `long_gap` | The account has a recommended window; failing that, nothing went out in the span, or 10 days or more passed between posts |

- One finding of each kind comes before a second of any, so two platforms' trends don't crowd out the rest.
- No rule names a cause. With figures never read there are no findings, and an empty list is a valid answer.
- **Proton** reads them with `get_social_findings` and starts there when asked how social media is doing. Its
  planning prompt and the request the server writes for Plan with Proton tell it to read the findings first and to
  say in its summary which finding a choice rests on.
- **Not there yet:** findings on followers, on pillars and on paid results; a finding's wording isn't translated.

### Campaigns and paid media

- **Campaigns** (`GET /api/social/analytics/campaigns`, `SocialAnalyticsWorkspaceService`) groups the Content tab's
  posts by their content campaign: posts out, how many were boosted, the first and last day, the median reach, the
  interactions added up, the interaction rate, the median `againstUsual`, the sample those stand on with its
  confidence, the best post and the posts themselves. Boosted posts and posts out under 2 days are counted, never
  compared. The posts in no campaign are one last row with no name. These are organic figures.
- **Paid media** (`GET /api/social/analytics/paid`, `SocialPaidMediaService`, rules in
  `Business/Social/SocialPaidRules.cs`) needs `social_ads:manage` as well as `social_analytics:view`: money is for
  those who run the ads. It answers from the ad account's stored days only.
  - **A campaign's result is what its goal asks for:** chats for Messages, leads for Leads, impressions for Seen.
    **Cost per result** is spend ÷ results, and for Seen spend per thousand impressions. No result is no cost
    (null), never a cost of zero.
  - **Totals** are spend, impressions and clicks beside the span before (the same number of days ending the day
    before `from`). Reach is left out: Meta's reach is per day, and adding days counts people twice.
  - **By goal** and **by campaign** (most spent first). A goal with no days in either span isn't listed, and a span
    nobody read is null, not zero.
  - **Where and who.** `SocialAdsReader` reads each campaign's days split four ways (`social_ad_breakdowns`:
    platform, platform and position, age and gender, country), replacing the read window's rows each time. The tab
    shows a split's top 10 parts by spend, each with its share of the split's spend. A part's `results` are chats or
    leads; a Seen campaign's parts have none. A split Meta refuses is logged and skipped, and the days themselves
    are still kept.
  - **Boosted posts.** Each boost with days in the span: the post's own reach and interactions as last read before
    the boost began (null when it wasn't read by then) and as last read now, beside what the ad spent and brought.
    The reading now includes the people the ad reached; Hourline doesn't subtract one from the other or call the
    difference the ad's doing.
  - The monthly cap and this month's spend come with it. Figures follow Meta's default attribution, and a day keeps
    settling for up to 28 days.
- **Not there yet:** leads and clients by boost (they are on the Leads page), link clicks, video plays and frequency
  for ads (the columns exist; nothing reads them until the probe confirms the fields), and the split by hour.
- **Proton** reads them with `get_social_campaign_results` and `get_social_paid_media`.

### What the platforms give

Meta's documentation lists what can be read; what the company's own accounts and token are actually given is learnt
by asking. A **check** (`POST /api/social/analytics/metric-checks/run`) asks for one of each figure in
`Business/Social/SocialMetricCatalog.cs` (Graph API v27.0, read 10 December 2026): the Instagram account's and the
Page's own, and those of the latest post, reel and story that went out on each (a story of the last 23 hours, since
its figures last a day). It only reads. Each figure's finding is kept in `social_metric_checks`, replaced by the next
check:

| Status | Meaning |
|---|---|
| `answers` | The platform gave it |
| `empty` | It took the question and gave nothing: too few followers or viewers, or nothing to count yet |
| `refused` | It refused, with its own reason in `note`: a missing permission, or a figure it no longer has |
| `not_asked` | Nothing of that kind went out lately, so there was nothing to ask about |

| Endpoint (under `/api/social/analytics`) | Permission | What |
|---|---|---|
| `GET /metric-checks` | `social_analytics:view` | `{ configured, checkedAt, metrics: [{ level, platform, metric, status, note }] }`, in the catalogue's order; empty before the first check. Never asks a platform |
| `POST /metric-checks/run` | `social_analytics:view` and `social:publish` | Asks the platforms (some eighty questions) and answers the same shape. `503 social_not_configured` until Meta is set up; `422 social_figures_just_read` within five minutes of the last; `503 social_unavailable` when a platform can't be reached, with what was asked until then kept |

- The Page's own figures are asked with the Page's own token; when that token can't be had, each of the Page's
  figures is `refused` with Meta's reason.
- Proton can't start a check (`ProtonCoverage`: `Open`). It reads the last one with `get_social_metric_checks`
  (15 Dec 2026), to say why a figure is missing.

- **Interactions** are likes, comments, shares and saves added up (`SocialAnalyticsRules`). Hourline adds nothing else
  to what the platforms report: no score, no rate of its own.
- A post's figures are its **latest reading**, whenever that was; a span's totals add up the posts that went out in it.
- **Proton** reads the Audience tab with `get_social_audience` and the Publishing tab with
  `get_social_publishing_times`; its planning prompt puts posts inside the recommended windows and says which.
- **Proton** reads the Overview with `get_social_analytics` and the Content tab with `get_social_content_performance`,
  from the same service as the page, and opens the page (`social_analytics`). Its prompt tells it never to add reach
  up, to say the sample and confidence with every comparison, and to say "not enough yet" for `not_enough`.

### Configuration (`Social:Analytics`)

| Setting | Default | Notes |
|---|---|---|
| `Enabled` | `true` | The daily reading. The integration tests switch it off and read by hand |
| `ReadDays` | `90` | How long after it went out a post's figures are still read (7 to 366) |

## Business outcomes

Reach and likes stop at the platform. This part follows a post further: to the company's website, to an enquiry and
to a client. It is built in steps; this section grows with them.

### Tagged links

A link to the company's website carries three tags, written by `Business/Social/SocialLinkRules.cs` and nowhere else:

| Tag | Value |
|---|---|
| `utm_source` | `instagram` or `facebook` |
| `utm_medium` | `social` for an ordinary link, `paid_social` for an ad |
| `utm_campaign` | `hl-c{id}` for a content campaign, `hl-bio` for an account's bio and anything outside a campaign |

- `GET /api/social/links?campaignId=&path=` (`social:view`) gives the four links to one page: each platform, ordinary
  and paid. No campaign means the bio's link; no path means the home page. An unknown campaign is `404`.
- **The link can only point at the company's website.** The address comes from `Website:PublicUrl`, and `path` must be
  a plain path: one leading slash, no query, fragment, host, backslash or space, at most 200 characters (`400
  validation_failed` otherwise).
- Hourline **doesn't put the link anywhere**: the page copies it, and a person pastes it into the bio, a story's link
  or a Facebook caption. A link in an Instagram caption can't be tapped, so most Instagram visits arrive under
  `hl-bio`, never under a post.
- Hourline's own boosts send people to a chat or a lead form, never the website, so they need no link.

### The visits those links brought

`SocialLinkVisitsJob` asks Google Analytics once a day (25 minutes after the API starts, then every 24 hours) for the
visits whose campaign tag starts with `hl-`, and `SocialLinkVisitsReader` keeps them in `social_link_visits`: one row
per day, source, medium and tag, with `sessions`, `visitors` (Google's active users) and `contact_sends` (the
`generate_lead` events of those visits).

- **Each reading covers the last 7 days** and puts what Google holds now in place of what was kept for them, since
  Google still adds to recent days. Older days are never touched.
- **Only Hourline's own tags are kept:** `hl-bio` and `hl-c{id}`, on `instagram` or `facebook`. Any other spelling of
  the medium counts as an ordinary visit.
- **Nothing is read while Google Analytics is off** (`GoogleAnalytics:Enabled`), and a failed reading waits for the
  next day: Google counts errors against a small quota ([website.md](website.md), "Analytics").
- **It undercounts.** Google Analytics only sees visitors who accepted the website's cookie question, so these are a
  floor, never the whole number. Totals only: nothing about one visitor is read or kept.

### Enquiries

Every message the public website's contact form sends is still emailed to the company, and since 11 December 2026 it
is also kept in `website_enquiries`, with the tags of the address its visitor arrived at (`source`, `medium`,
`campaign`: the website sends them with the form, [website.md](website.md), "The contact form").

- **Kept after the email, never instead of it.** A message is stored only once its email was sent, and a failure to
  store it is logged and costs the visitor nothing. A robot's message is kept nowhere.
- **The tags are the visitor's own address bar**, so they are untrusted: each is trimmed and lower-cased, and kept only
  when it is letters, digits, dot, dash and underscore within its length (`SocialEnquiryRules.Tag`). A bad tag is
  dropped; the message is kept without it.
- **The platform is named only for Hourline's own links** (`hl-bio`, `hl-c{id}` with `instagram` or `facebook`). Any
  other enquiry shows its `source` as text and no platform: unknown, never "not from social media". Most visitors
  arrive untagged.
- **Following it up** works as for leads: new, contacted, became a client or not interested, a note, who handled it and
  when. **Became a client** needs the client (`clientId`), and a client with no source yet gets one: Instagram or
  Facebook when the enquiry's link said so, otherwise Website.
- **Personal data.** Only holders of `social_enquiries:view` see them: social media's admins and the super admins by
  default. An enquiry that no client came of is **deleted 12 months after it arrived** (`SocialEnquiryCleanupJob`, once
  a day); one linked to a client stays. `deletedOn` says the day.

| Method and path | What it does |
|---|---|
| `GET /api/social/enquiries?status&search&page&pageSize` | A page of enquiries, newest first, with how many are new |
| `GET /api/social/enquiries/{id}` | One enquiry with its whole message |
| `PATCH /api/social/enquiries/{id}` | Its status, a note, and the client it became |

Proton reads them with `get_social_enquiries` and `get_social_enquiry`, and marks one through a card
(`propose_social_contact_status`, 15 Dec 2026), never on its own.

### The funnel

`GET /api/social/analytics/outcomes?from&to&platform` (`social_analytics:view`, the last 30 days by default) puts the
steps side by side for each content campaign that had a post out, a visit or an enquiry in the span, for the bio link,
and in total (`SocialOutcomeRules`, `SocialOutcomesService`). The Campaigns tab shows it, and Proton reads it with
`get_social_outcomes`.

| Step | Where it comes from | How it is counted |
|---|---|---|
| `postsOut`, `postReach` | The Content tab's posts of the span | The reach of the campaign's posts added up: someone who saw two posts counts twice |
| `sessions`, `visitors`, `contactSends` | `social_link_visits`, the days of the span | Google Analytics' count, a floor; null when the visits were never read (`visitsReadAt`) |
| `enquiries` | `website_enquiries` received in the span with the link's tag | Hourline's own count |
| `clients` | Those enquiries marked **Became a client** | Each client once |
| `agreedRevenue` | The shared money roll-up (`MoneyRollup.ClientMoney`) | USD net of TVA, every project of those clients the caller can see; null without `financial:view` |

- **No conversion rates.** Each step is counted by a different system over its own population (Meta's reach, Google's
  consenting visitors, Hourline's stored enquiries), so the API gives no ratio between two steps and nothing divides
  one by another.
- **The revenue is the client's, not the post's.** It is the agreed amount of all of that client's projects, whenever
  agreed: what the relationship is worth, never what one link "earned". A client two links brought counts once in the
  total.
- **Untraced enquiries** (`untracedEnquiries`, `untracedClients`) arrived by a link Hourline didn't tag. Where they
  came from is unknown, never "not from social media": an Instagram caption can't carry a link, so most visitors type
  the address or use the bio link.
- **With a platform**, only that platform's visits and enquiries count; untraced enquiries have no platform and are
  counted whatever it is.
- **Hourline's own boosts** send people to a chat or an instant form, not to the website, so they add nothing here;
  their results are the Paid media tab's.

## Ads

The company's Facebook and Instagram ads, decided by the owner on 8 December 2026: the goal is being seen, getting
messages and collecting leads; **only super admins spend money**; and **ad spend is a company expense**, never a
project's. Built against the fake Meta: nothing calls Meta's ads API until the ad account is set (`Social:Ads`).

**How Meta builds an ad.** A campaign (its goal), an ad set (budget, dates, who sees it, where) and the ad (what is
shown). A boost makes one of each, with the ad pointing at a post that already went out. One ad has one goal, so each
boost picks **Seen** (`OUTCOME_AWARENESS`, optimised for reach), **Messages** (`OUTCOME_ENGAGEMENT`, chats on Messenger
or Instagram Direct) or **Leads** (`OUTCOME_LEADS`, one of the Page's instant forms on the Facebook post). The Ads page
shows all three results side by side. Its reach is each day's reach added up, so someone reached on two days counts
twice, and the page calls it "Daily reach, added up"; a Seen campaign's result is that reach, shown once. Meta reviews each ad, and charges the card on the ad account: Hourline never holds
or enters payment details.

**Permissions.** `social_ads:manage` (Money sensitivity) sees the ads and their spend, boosts, pauses, starts again,
stops and sets the caps. `social_leads:view` sees the leads and marks them. Both are limited to the area and held only
by super admins (`SuperAdminOnly`); either can be given by hand to one of the area's staff. Social media's staff hold
neither by default.

**Reading** (`SocialAdsJob`, `SocialAdsReader`). Once a day every campaign on the ad account is read: its status (Meta's
`effective_status`, read as `SocialAdRules.StatusOf`), and its days of the last `ReadDays` (spend, reach, impressions,
clicks, chats started, leads), one `social_ad_metrics` row a day that a later reading replaces, as late charges settle.
Campaigns made in Ads Manager are read in too, marked "made in Ads Manager", with their goal taken from their objective
(anything else is `other`). A boost still being made is left to its own steps.

**Boosting** (`POST /api/social/ads/boosts`). Only a post or reel that went out can be boosted, never a story. The rules
(`SocialAdRules.CheckBoost`, pure):
- a goal, and a daily or a total budget of at least `MinDailyBudget` a day, for 1 to 90 days from now;
- the audience: countries, or cities with a radius (1 to 80 km), ages 18 to 65+, optional interests, Facebook,
  Instagram or both, always including the post's own platform; places and interests come from Meta's search
  (`GET /api/social/ads/targeting`);
- Messages needs where people write (Instagram Direct needs Instagram); Leads needs one of the Page's forms
  (`GET /api/social/ads/lead-forms`) and the Facebook post;
- **housing** (Meta's special category, for an ad about selling or renting homes): every age, no interests, and cities
  of at least 15 km;
- **the caps** (`PUT /api/social/ads/caps`, columns on `social_settings`, in the ad account's currency): what one boost
  plans to spend (its total, or daily × days), and what the boosts started this calendar month plan, failed and refused
  ones left out. A boost past either is refused (`social_ad_cap_exceeded`). When the month's real spend reaches its cap,
  the super admins are told once.

**Never spending twice.** The campaign, the ad set and the ad are each made **paused** and their ids saved before the
next is asked for. Only the last step switches them on, the ad and ad set first and the campaign last, so nothing spends
before it. A refused or unreachable step leaves the boost `failed` with Meta's reason, to try again from where it stopped
(`POST .../{id}/retry`). A first step whose answer was lost may have made the campaign: its name carries
`(Hourline #id)`, and a retry takes that campaign rather than make another. A paused campaign left behind this way never
spends and isn't shown.

**Pause, start again, stop** (`/pause`, `/resume`, `/stop`). Stop archives the campaign at Meta and can't be undone.

**Company expense.** The company overview's **Advertising** line (`advertising`, `unconvertedAdvertising`) is each day's
spend converted at that day's rate, part of `expenses` and `netProfit`; the monthly chart and the monthly report carry it
too ([company.md](company.md)). Financials and projects never do.

**Notifications** (to holders of `social_ads:manage`): `social_ad_rejected`, `social_ad_finished`,
`social_ad_cap_reached`. A push never shows an amount.

### Ad endpoints

| Method and path | What it does |
|---|---|
| `GET /api/social/ads?from&to&goal&status&search&postId` | The period's totals (spend, reach added up by day, clicks, messages, leads, cost per message and lead), every campaign with what it spent and brought in the period (its reach added up by day too), and the caps |
| `GET /api/social/ads/suggestions` | The posts most worth boosting, with the company's mark (see "Worth boosting") |
| `GET /api/social/ads/{id}` | One campaign: its audience, and its days since it started |
| `POST /api/social/ads/refresh` | Reads the ad account now; refused within five minutes of the last |
| `POST /api/social/ads/boosts` | Boosts a published post |
| `POST /api/social/ads/{id}/retry`, `/pause`, `/resume`, `/stop` | As above |
| `GET`, `PUT /api/social/ads/caps` | The two caps, this month's planned and real spend |
| `GET /api/social/ads/targeting?kind=place|interest&q=` | Meta's countries and cities, or interests |
| `GET /api/social/ads/lead-forms` | The Page's instant forms |

All need `social_ads:manage`. Without the ad account, reading the page works and everything that asks Meta is `503
social_ads_not_configured`.

### Configuration (`Social:Ads`)

| Setting | Default | Notes |
|---|---|---|
| `Enabled` | `false` | Needs `Social:Meta` on too; the token needs `ads_read`, `ads_management` and `leads_retrieval` |
| `AdAccountId` | | The ad account's id, with or without `act_` |
| `ReadingEnabled` | `true` | The reading job. The integration tests switch it off and read by hand |
| `ReadDays` | `7` | How many days back each reading asks for a campaign's days (3 to 90) |
| `LeadsEveryMinutes` | `15` | How often new leads are read (5 to 240) |
| `MinDailyBudget` | `1` | The least a boost may spend a day, in the account's currency |

**Not tried against real Meta yet.** The field names follow Meta's docs for v27 (objectives, `destination_type`, the
lead form on an existing post, `special_ad_categories`, the insights actions). The first real boost, once the ad
account exists, is one small one the owner approves first ($1 a day for a day), checked in Ads Manager and here.

## Leads

Who filled in one of the Page's instant forms. Read every `LeadsEveryMinutes` from every form of the Page (Meta's
webhook needs a public address and another app review, so it can come later), each lead once by Meta's id. The name,
phone and email are taken out of Meta's standard questions; every other answer is kept as it was asked
(`SocialAdRules.SplitLead`). A lead's status is new, contacted, became a client or not interested, with a note and who
handled it. **Make a client** opens the usual client form filled in, then links the lead to the new client
(`PATCH /api/social/leads/{id}` with `became_client` and its `clientId`): there is no second way to make clients.

The Leads page shows each lead as a card: what they answered (as chips, the form's keys turned into words), Call,
WhatsApp and Email buttons, where they came from, and a "waiting" mark on a lead still new after a day. The lead's
window puts the contact buttons on top, the answers in a grid, and the status as buttons. An ad's own page shows the
same cards for the leads that ad brought (`GET /api/social/leads?campaignId=`), for a Leads ad or any ad that brought
some, to holders of `social_leads:view`.

Leads are personal data: they show only to holders of `social_leads:view`, never in a log, and a notification says only
how many arrived and from which campaign (`social_lead_received`).

| Method and path | What it does |
|---|---|
| `GET /api/social/leads?status&campaignId&search&page&pageSize` | A page of leads, newest first, with how many are new; each row carries its form answers, so the page and Proton's `get_social_leads` show what each one wants |
| `GET /api/social/leads/{id}` | One lead with its answers |
| `PATCH /api/social/leads/{id}` | Its status, a note, and the client it became |

Proton reads one with `get_social_lead` and marks it through a card (`propose_social_contact_status`) for someone who
holds `social_leads:view`.

## Worth boosting

Which published posts are most worth boosting (`GET /api/social/ads/suggestions`, `social_ads:manage`). A suggestion
only: it never sets a budget and never boosts. The Ads page shows it as **Worth boosting**: a "Your mark" line (the
types the company mostly gets, from how many client projects), ending in a "!" when projects lack a type or an area
(hovering it says how many; clicking it opens the projects), then each post with its score, its project and type with
the suggested countries to boost in beside them (where clients of its type live), a Why button that shows its reasons,
and a Boost button that opens the Boost window with those countries filled in; Proton reads it with
`suggest_social_boosts`.
It is worked out each time it is read, from figures already stored, and calls no model.
`Business/Social/BoostSuggestionRules.cs`:

- **The mark** is the project types the company mostly gets, from the client projects (every domain, internal ones
  left out) that started or finished in the last 3 years. A type's share is half its share of the typed projects and
  half its share of their agreed revenue in USD (the shared calculator's, so a site's live agreed amount counts). The
  mark is every type with at least 15%, and always the top three.
- **Usual size:** the middle half (25th to 75th percentile) of a type's areas, once at least 3 of its projects have one.
- **Where their clients live:** the 3 countries most of a type's clients live in, each client counted once.
- **A post's project** is its campaign's (or its campaign's website project's linked project), else the project most
  of its pictures came from.
- **Score out of 100** for each published feed post or reel (stories can't be boosted) of the last 180 days:

  | Part | Points | How |
  |---|---|---|
  | Fits the mark | 50 | Its type's share ÷ the top type's share; 0 with no project or no type |
  | Usual size | 10 | Its project's area is in its type's usual range |
  | Did well on its own | 35 | Its percentile among the same platform's posts of the last 90 days: half reach, half interactions ÷ reach |
  | Fresh | 5 | Full up to 60 days, nothing from 180 |

- Left out: posts boosted now or in the last 30 days, and posts less than 2 days old, whose figures haven't settled.
- The top 5 come back with their reasons in words, the mark with each type's share, usual size and countries, and what
  couldn't be counted (projects with no type or area, clients with no country), so the user knows how far to trust it.

Inspired by Meta Business Suite (it suggests boosting posts that already do well) and Hootsuite's boost rules
(engagement above the account's own average); the mark is what neither can know. Lookalike audiences built from the
client list are left out: they would send clients' details to Meta.

## Talking to Meta

`MetaGraphClient` (`IMetaClient`):
- Every call names the Graph API version (`Social:Meta:GraphVersion`).
- **The token travels in the `Authorization` header**, and every call made with it carries an `appsecret_proof` (the
  token's HMAC-SHA256 under the app secret), so a leaked token alone is refused once the app requires the proof (Meta
  app, App settings, Advanced, "Require app secret").
- **Nothing about its requests is logged by the HTTP client factory** (`RemoveAllLoggers`): the token inspection has
  the token in its address. The client logs Meta's status, error code, type and trace id only.
- **Failures:** a refusal (a `4xx` with Meta's error) is a `MetaRefusedException` for the service to explain. A `5xx`,
  a `429`, Meta's own limit codes (4, 17, 32, 613), a timeout or an answer that isn't JSON is
  `503 social_unavailable`. The client retries nothing; the publisher decides what a new try may safely repeat
  ([Publishing](#publishing)).
- **Publishing to the Page** uses the Page's own token (asked for with the configured one, never kept), with its own
  `appsecret_proof`. Instagram's calls use the configured token.
- The integration tests use `FakeMeta` and never call Meta. `MetaGraphClientTests` checks the requests it builds and
  how it reads Meta's answers, against a stub.

## Configuration (`Social:Meta`)

| Setting | Default | Notes |
|---|---|---|
| `Enabled` | `false` | With it on, the API doesn't start without the four values below. `META_ENABLED` in the server's `.env` |
| `AppId` | empty | The Meta app's ID, a number. `META_APP_ID` |
| `AppSecret` | empty | **Secret.** User secrets locally, `META_APP_SECRET` in the server's `.env` |
| `AccessToken` | empty | **Secret.** The system user's access token (or a Page token that doesn't expire). User secrets locally, `META_ACCESS_TOKEN` in the server's `.env` |
| `PageId` | empty | The Facebook Page's ID, a number. The Instagram account is the one linked to it. `META_PAGE_ID` |
| `GraphVersion` | `v27.0` | The Graph API version every call names. Meta keeps a version for about two years |
| `TimeoutSeconds` | `15` | How long one call to Meta may take (1 to 60) |
| `UploadTimeoutSeconds` | `180` | How long Facebook may take to fetch a video it is handed (15 to 900) |

### Setting it up

1. **In Meta** (once):
   - a business portfolio (business.facebook.com) that owns everything;
   - the company's Facebook Page, created inside it;
   - the Instagram account switched to a professional (Business) account and linked to the Page;
   - a Meta app of the portfolio, with the use cases "Manage everything on your Page" and "Manage messaging & content
     on Instagram" (the **Facebook Login** setup), and the permissions `pages_show_list`, `pages_read_engagement`,
     `pages_manage_posts`, `instagram_basic`, `instagram_content_publish` and `business_management`, plus
     `read_insights` and `instagram_manage_insights` so the figures can be read ([Analytics](#analytics));
   - a **system user** (Business settings, System users) with the Admin role, given the app, the Page and the Instagram
     account, and a token generated for it with those permissions.

   Posting to the company's own Page and Instagram account needs no App Review: Standard Access covers people with a
   role on the app, and the system user has one.
2. **The API.** The secret and the token never go into a chat, an issue or the repository.
   - Locally (cmd):

     ```bat
     dotnet user-secrets set "Social:Meta:AppId" "<app id>" --project ID-Indetails.api
     dotnet user-secrets set "Social:Meta:AppSecret" "<app secret>" --project ID-Indetails.api
     dotnet user-secrets set "Social:Meta:AccessToken" "<access token>" --project ID-Indetails.api
     dotnet user-secrets set "Social:Meta:PageId" "<page id>" --project ID-Indetails.api
     dotnet user-secrets set "Social:Meta:Enabled" "true" --project ID-Indetails.api
     ```
   - On the server: `META_APP_ID`, `META_APP_SECRET`, `META_ACCESS_TOKEN`, `META_PAGE_ID` and `META_ENABLED=true` in
     `.env`, then `docker compose -f docker-compose.prod.yml up -d api` (or run Deploy).
3. **Check it:** Social media, Settings, "Check connection". Both accounts should read `ok`.
4. **Changing the token:** generate a new one, put it in `.env`, restart the API as above, check the connection, then
   revoke the old one in Meta.

## What Meta allows (for the phases to come)

Read from Meta's developer documentation on 3 December 2026. Its own pages disagree on some numbers, so the ones
marked "to settle" will be settings, not constants, and the first real posts settle them.

- **Instagram pictures** must be JPEG, at most 8 MB, 320 to 1440 px wide, with a shape between 4:5 and 1.91:1 (9:16 for
  a story). Meta downloads each from a public address, so Hourline will hand it a short-lived signed link.
- **Instagram reels:** MP4 or MOV, H.264 or HEVC with AAC sound, 23 to 60 fps, at most 1920 px wide, 3 seconds to 15
  minutes, at most 300 MB. **Facebook reels:** 9:16, at least 540 × 960, 3 to 90 seconds.
- **Instagram has no scheduling**, and a prepared post (a container) expires after 24 hours. Hourline schedules every
  platform itself.
- **Limits:** Instagram publishes 50 posts in 24 hours through the API (one guide says 100: to settle) and prepares
  400 containers; a carousel is one post of up to 20 items (older pages say 10: to settle). Facebook takes 30 reels in
  24 hours.
- **Captions on Instagram:** 2,200 characters, 30 hashtags, 20 mentions. Alt text on pictures, up to 1,000 characters.
- **Not available through the API:** filters, licensed music, shopping tags, and a story's link, poll and location
  stickers. Instagram's API can't delete a post.

## What is built, and what comes next

| Phase | What | State |
|---|---|---|
| 1. Foundations | The domain, its permissions, the settings and the connection to Meta | **Built** |
| 2. Library | Pictures in the content store (originals, working copies, thumbnails), website pictures brought in, and the hourly clean-up | **Built** |
| 3. Posts and publishing pictures | Posts, a target per place, the checks, pictures made ready, and Publish now to Facebook and Instagram (a post of one or several pictures, a story, text alone) | **Built** |
| 4. Scheduling, approval and the Calendar | Posts set for a later time, sent for approval, sent back or taken back; the calendar and the Instagram grid; notifications, the live signal, late posts and the daily look at the connection | **Built** |
| 5. Image editor | Crop to each platform's shape, light and colour, text, the logo | **API built** (an edited picture kept as the ready file, with the editor's saved state; the logo and the closing line). The editor itself is the client's |
| 6. Proton | Campaigns, a project's pictures brought into the library, Proton's read tools and pages, looking at pictures, and its cards to draft a post, plan a campaign and send a draft for approval | **API built** |
| 7. Video | Videos in the library, a post's video cut with ffmpeg (the part kept, 9:16, a cover, a title, the logo), reels and video stories on both platforms | **API built** |
| 8. Permission-request PDF | A letter asking a client's permission to share their project, to download or email; never required | **API built** |
| 9. Analytics | Each account's followers and each post's reach, views and interactions read from the platforms once a day, shown by span and by post, with a Proton tool | **API built** (ahead of video and the permission letter, which don't depend on it) |

**Proton** reads the area, makes and keeps drafts, campaigns and the library in order through cards, marks leads and
enquiries, moves an ad on a strong card, and schedules with a notice when asked ([Proton](#proton)); it never approves
or publishes.
