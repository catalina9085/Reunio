# Reunio - Project Status and Implementation Roadmap

Audit date: 2026-12-12. Scope: backend (`backend/`), backend tests (`backend.Tests/`), mobile app (`mobile/`), local database (SQL Server LocalDB), EF Core tooling.

This was an **audit and planning** exercise. No feature was implemented, no migration was generated or applied, the `Reunio` database was not modified, and no Azure resource was created or contacted.

**How to read the claims in this document**

| Tag | Meaning |
|---|---|
| **[V]** | Verified: I ran a command or read the exact code/data and observed it. |
| **[I]** | Inferred: follows from code or evidence I read, but I did not observe it at runtime. |
| **[U]** | Unverified: could not be checked in this audit (reason given). |

---

## 1. Executive summary

**State in one sentence:** the backend has a well-designed, well-tested *core* (database model, analyze/publish workflow with tickets, idempotency and notifications), but it is **not a runnable application yet**: 9 of its 12 service/gateway interfaces have no implementation, only 1 service (the ticket service) is registered in dependency injection, there is no way to sign in locally, and the mobile app does not talk to the backend at all (everything runs on mock data).

**What works today [V]**
- LocalDB is installed, the `Reunio` database exists, EF model == model snapshot, and the connection string / `DbContext` / design-time factory all work.
- `dotnet build` succeeds; **72/72 backend tests pass** (publish/analyze business rules against real LocalDB databases).
- The API process starts, serves OpenAPI anonymously and returns 401 for protected endpoints.
- Mobile: `tsc --noEmit` clean, `expo lint` clean, i18n parity check clean, Android bundle (`expo export`) builds.

**What blocks local functionality [V unless tagged]**
1. **One migration is not applied.** The DB has only `InitialCreate`; `AddAnalysisTicketClaims` is pending. Any publish against the current DB would fail (the code queries the missing `AnalysisTicketClaims` table). Nothing in the app applies migrations. (Not applied: awaiting your approval.)
2. **No service is registered in DI and 9 of 12 service/gateway interfaces have no implementation.** All 24 endpoints compile but cannot work at runtime [I - controllers can't be reached without a token, but the missing registrations are certain from `Program.cs`].
3. **No local authentication.** The API only accepts Entra External ID tokens; `appsettings.json` has placeholders, and there is no dev alternative. The mobile "demo user" has no token, so it would get 401 from the real API.
4. **No local storage and no AI provider**: `IBlobStorageService` and `IAIClient` have only test fakes.
5. **Mobile is 100% mock-backed**; `posts.service.ts` is the only API wrapper and nothing imports it. Its types also do not match the backend DTOs in many places (section 5.3).
6. **`dotnet ef` tool problem (root cause found, section 3.1).** Not a blocker for EF itself (it works), but it breaks the documented command.

**Recommended immediate next task:** fix the EF tool resolver cache, then (with your approval) apply the one pending, purely additive migration; then build the local-development foundation (dev auth + `ICurrentUserService` + local blob storage + DI skeleton). Details in sections 9 and 11.

---

## 2. Current architecture

```
Mobile (Expo / React Native / TS / Expo Router)
  contexts: Auth, Reports, Notifications, PublishDraft, Toast
  services: api.ts (fetch + token provider), auth.ts (Entra PKCE), posts.service.ts (unused), mockAI.ts
  data:     data/mock.ts (sample posts, comments, organizations, notifications, demo user)
        |  (not connected today)
        v
ASP.NET Core Web API (.NET 10)   JWT bearer (Entra External ID) + fallback "authenticated" policy
  Controllers (6, 24 endpoints) -> Service interfaces -> [implemented: Analysis, Publishing, TicketService, PostMapper]
  Gateways:  IAIClient (no impl) | IBlobStorageService (no impl)
  EF Core 10 -> SQL Server LocalDB (dev)  -> Azure SQL (later)
  Analysis tickets: ASP.NET Data Protection (signed, encrypted, time-limited); single-use enforced in SQL
```

Key design decisions already in the code (all good, keep them) **[V]**:
- Enums travel as strings; JSON camelCase (`Program.cs`).
- Cursor (keyset) pagination everywhere; opaque `PageCursor`.
- AI output is treated as untrusted: only candidate ids that were sent are kept, scores clamped, text truncated (`PostAnalysisService.ValidateMatches/SanitizeCondition`).
- Publish never *depends* on AI: failures give `IsAiAvailable=false` and publishing still works.
- Idempotent publish: `Post.Id == PublishId`; ticket single-use via `AnalysisTicketClaim` primary key.
- Exact coordinates stored; blurred for other users when `IsLocationApproximate`.
- Users are anonymized, never hard-deleted.

Environment facts **[V]**: .NET SDK 10.0.401 (and 10.0.201), runtime 10.0.12, Node 22.23.2, npm 10.9.8. Expo SDK 58 / React Native 0.88.1 / React 19.3 / TypeScript 6.0.3.

Repository facts **[V]**:
- **No Reunio code is committed.** `HEAD` contains only `.gitignore`, `README.md` and the unrelated `teme_sma/` coursework. 39 files are staged; most of `backend/`, `mobile/`, `docs/`, `backend.Tests/` are untracked. A remote exists (`origin` on GitHub).
- `backend.Tests/` has no `.gitignore`, so its `bin/` and `obj/` (hundreds of DLLs) show as untracked and would be committed.
- `mobile/.env` is staged (added to the index; not yet in `HEAD`). It contains one variable name (`EXPO_PUBLIC_API_URL`); I deliberately did not print its value. The mobile `.gitignore` only ignores `.env*.local`, so `.env` is not ignored. It holds no secret by design (`EXPO_PUBLIC_*` is bundled), but it should be per-developer, not committed.
- `README.md` contains only `dotnet run --project backend`. The repo lives inside OneDrive (sync of `node_modules`, `bin/obj` is a practical risk [I]).
- `description.txt` (design brief) still says "Node.js backend"; the real backend is ASP.NET Core.

---

## 3. Local database and migration status

### 3.1 Findings (verified)

| Check | Result |
|---|---|
| SQL Server LocalDB installed | **Yes** - v15.0.4153.1 (SQL Server 2019 engine), instance `MSSQLLocalDB`, auto-create = Yes. |
| Instance running | It was **Stopped** when the audit started (it auto-starts on first connection). I started it (`sqllocaldb start`) to inspect the DB. |
| `Reunio` database exists | **Yes** - ONLINE, created 2026-10-28, compatibility level 150. |
| Connection string | `appsettings.Development.json` -> `Server=(localdb)\MSSQLLocalDB;Database=Reunio;Trusted_Connection=True;TrustServerCertificate=True` - correct. `appsettings.json` has an empty `ReunioDb`, so a non-Development run has no connection string (expected). |
| `Program.cs` DbContext | Correct: `UseSqlServer(GetConnectionString("ReunioDb"), EnableRetryOnFailure())`. The publish transaction correctly runs inside `CreateExecutionStrategy()`. `Program.cs` never calls `Migrate()` (migrations are manual). |
| `DesignTimeDbContextFactory` | **Works.** It hard-codes `Server=(localdb)\mssqllocaldb;Database=Reunio;Trusted_Connection=True;` (does not read appsettings, no `TrustServerCertificate`); `dotnet ef dbcontext info` and `migrations list` both connected fine. Instance names are case-insensitive. Minor: it would silently point at LocalDB `Reunio` even if you intended otherwise - acceptable for dev. |
| Package/tool versions | `Microsoft.EntityFrameworkCore.SqlServer` 10.0.13, `Microsoft.EntityFrameworkCore.Design` 10.0.13, tool `dotnet-ef` 10.0.13 - **compatible**. (`Microsoft.AspNetCore.OpenApi` is 10.0.12 vs JwtBearer 10.0.13 - harmless skew.) |
| Migrations in project | `20261028152900_InitialCreate`, `20261212115916_AddAnalysisTicketClaims`, plus `ReunioDbContextModelSnapshot`. |
| Migrations applied | `__EFMigrationsHistory` exists with exactly **one** row: `20261028152900_InitialCreate` (ProductVersion 10.0.13). `dotnet ef migrations list` reports `AddAnalysisTicketClaims (Pending)`. History is consistent with the project (no orphan rows, no gaps). |
| Model vs snapshot | `dotnet ef migrations has-pending-model-changes` -> **"No changes have been made to the model since the last migration."** A new migration is **not** required. |
| Live schema vs model | I compared the live catalog (columns, types/lengths, nullability, indexes incl. the filtered unique index, 11 CHECK constraints, 11 FKs and their delete actions) with `ReunioDbContext`: **identical, except the table `AnalysisTicketClaims` does not exist**. (Comparison by inspection of catalog queries against the model, not an automated schema diff.) All tables are empty (0 rows in `Users`, `Posts`, `Organizations`, ...). |

### 3.2 The pending migration (what it contains)

`dotnet ef migrations script InitialCreate AddAnalysisTicketClaims` (generated to a temp file, not executed) is **purely additive**:

```sql
CREATE TABLE [AnalysisTicketClaims] (
    [AnalysisId] uniqueidentifier NOT NULL,
    [PostId]     uniqueidentifier NOT NULL,
    [ClaimedAt]  datetimeoffset   NOT NULL,
    [ExpiresAt]  datetimeoffset   NOT NULL,
    CONSTRAINT [PK_AnalysisTicketClaims] PRIMARY KEY ([AnalysisId]),
    CONSTRAINT [FK_AnalysisTicketClaims_Posts_PostId] FOREIGN KEY ([PostId]) REFERENCES [Posts] ([Id]) ON DELETE CASCADE
);
CREATE UNIQUE INDEX [IX_AnalysisTicketClaims_PostId] ON [AnalysisTicketClaims] ([PostId]);
INSERT INTO [__EFMigrationsHistory] ... '20261212115916_AddAnalysisTicketClaims' ...
```

It drops/alters nothing and the database has no data, so applying it is low risk. **Why it is genuinely needed:** `PostPublishingService.FindPublishedAsync` queries `db.AnalysisTicketClaims` on *every* publish, so publishing fails on the current DB. The 72 tests don't catch this because they build throwaway databases with `EnsureCreated()`, not with migrations. **Not applied; awaiting approval.**

### 3.3 Root cause of the `dotnet ef` problem (verified, reproduced)

Symptoms: `dotnet tool restore` says success, `dotnet tool list --local` shows `dotnet-ef 10.0.13`, but `dotnet ef` / `dotnet tool run dotnet-ef` say "Run `dotnet tool restore`"; running the shim from the NuGet cache fails with a `.store` path error.

**Cause 1 - a stale entry in the tool resolver cache (the real bug).**
- `dotnet tool run` does not look in the NuGet cache; it consults `%USERPROFILE%\.dotnet\toolResolverCache\1\dotnet-ef`.
- That file contains one entry (`10.0.13`, `net10.0`, `any`) whose `PathToExecutable` is
  `C:\Users\catal\AppData\Local\Temp\cursor-sandbox-cache\97cb0512...\nuget\dotnet-ef\10.0.13\tools/net8.0/any/dotnet-ef.dll`.
- That path **does not exist** (checked). The package really is at `C:\Users\catal\.nuget\packages\dotnet-ef\10.0.13` (checked).
- The entry points into a **Cursor agent sandbox** NuGet cache. Agent sandbox shells set `NUGET_PACKAGES` to such a folder (checked: `NUGET_PACKAGES=...\cursor-sandbox-cache\...\nuget` in my sandbox shell), and a tool restore run from such a shell records that location in the *shared* per-user resolver cache.
- Why a later restore in your normal terminal doesn't repair it **[I]**: restore finds an existing entry with the same key (package/version/TFM/RID) and keeps it, so the stale path survives. This matches the observed file timestamps and behavior but I did not read the CLI source.

**Cause 2 - the shim error is expected, not a bug.** The `shims\win-x64\dotnet-ef.exe` inside the NuGet package is a *template* that the SDK copies next to a `.store\` folder for *global* tools. Run in place it looks for `.store\dotnet-ef\10.0.13\...` relative to itself and fails with exactly the message you saw. It was never a valid way to run a *local* tool.

**Proof (isolated, nothing in your profile touched):** with `DOTNET_CLI_HOME` pointed at an empty temp folder and `NUGET_PACKAGES` = your real cache, `dotnet tool restore` + `dotnet tool run dotnet-ef --version` works (prints `10.0.13`) and writes a correct entry (`C:\Users\catal\.nuget\packages\dotnet-ef\10.0.13\tools/net8.0/any/dotnet-ef.dll`). With that setup `dbcontext info`, `migrations list`, `has-pending-model-changes` and `migrations script` all ran fine.

**Options to fix permanently (need your OK because they touch your user profile, not the repo):**
1. Delete the stale cache file `%USERPROFILE%\.dotnet\toolResolverCache\1\dotnet-ef` (it is only a cache; it is regenerated), then run `dotnet tool restore` once **in your own terminal** (not from an agent shell). Recommended.
2. Or install the tool globally: `dotnet tool install -g dotnet-ef --version 10.0.13` (avoids the local resolver cache).
3. Prevention: don't run `dotnet tool restore` from an agent/sandbox shell; if it must be done there, set the same `NUGET_PACKAGES` as your terminal.

Other notes: the manifest `backend/dotnet-tools.json` is valid, `isRoot: true`, and is the only manifest up the directory tree. A newer tool (11.0.1) is available but the project is on EF 10, so keep 10.0.13.

### 3.4 Other environment/quality findings
- **NU1903** (high-severity advisory GHSA-jhxf-6qff-p2jg) on transitive `Microsoft.Bcl.Cryptography 10.0.2`, reached via `Microsoft.IdentityModel.Tokens 8.19.2` (from JwtBearer) and `Microsoft.Data.SqlClient 6.1.7` (from EF SqlServer). Pre-existing; appears on every build/test/EF command. Fix by pinning a patched version with a direct `PackageReference` (the project already does this for `System.Security.Cryptography.Pkcs`). I did not look up which version is patched.
- Data Protection keys (used for tickets) use the default key ring location locally **[I]**; tickets therefore survive API restarts on the same Windows user profile. Must be centralized for deployment (already flagged in `Program.cs`).

---

## 4. Backend implementation status

Legend for state: **1** implemented and functional - **2** implemented, not fully tested - **3** partially implemented - **4** interface/structure only - **5** not implemented - **6** blocked by external dependency.

### 4.1 Endpoints (24) - all currently **cannot work at runtime**

| Controller | Endpoints | Needs (unregistered / unimplemented) |
|---|---|---|
| `PostsController` | `POST analyze`, `POST` (publish), `GET` feed, `GET mine`, `GET saved`, `GET {id}`, `PUT {id}`, `POST {id}/resolve`, `PUT/DELETE {id}/save`, `POST {id}/report` (11) | `ICurrentUserService`, `IPostService`, `IPostAnalysisService`, `IPostPublishingService` |
| `CommentsController` | `GET`, `POST` on `api/posts/{postId}/comments` (2) | `ICommentService`, `ICurrentUserService` |
| `NotificationsController` | `GET`, `GET unread-count`, `POST {id}/read`, `POST read-all` (4) | `INotificationService` |
| `MapController` | `GET api/map` (1) | `IMapService` |
| `OrganizationsController` | `GET nearby`, `GET {id}` (2) | `IOrganizationService` |
| `UsersController` | `GET/PUT/DELETE api/users/me`, `PUT me/notification-preferences` (4) | `IUserService` |

Verified: the app boots and returns 401 on `/api/posts` and `/api/users/me`, and 200 on `/openapi/v1.json`. Even with a valid token, controller activation would throw because the services are not registered **[I]**.

### 4.2 Feature-by-feature

| Area | State | Notes |
|---|---|---|
| EF model, relationships, constraints, indexes | **1** | 8 entities. Cursor indexes, unique index per (post,reporter), filtered unique index for possible-match notifications, 11 CHECK constraints, delete behaviours thought through. Matches live DB. |
| DTOs / API contracts | **1** (code) | Consistent, well documented. Contract vs mobile: see 5.3. |
| Validation | **2** | DTO attributes + `IValidatableObject` + `PostFormRules` + `PhotoRules` (magic-byte sniffing, size, count). Rules are tested; HTTP-level multipart binding is untested **[U]**. |
| Error handling | **2** | `ApiExceptionHandler` maps domain exceptions to ProblemDetails (message goes in `detail`, `title` is generic). No tests. |
| Pagination | **3** | `PageCursor` + `CursorPageDto` done (untested); no list service exists to use it. |
| Authentication | **6** | JwtBearer wired to Entra External ID; `AzureAd` values are placeholders. No local identity option (see roadmap P2). |
| Authorization | **3** | Global "must be authenticated" fallback policy; `/openapi` opted out. Ownership checks (edit/resolve own posts) are specified in `IPostService` docs but unimplemented. No roles/admin. |
| Current user (create on first sign-in) | **4** | `ICurrentUserService` only. |
| Posts: feed, details, mine, saved, update, resolve, save/unsave, report | **4** | `IPostService` only. Behavior contracts are documented in the interface comments. |
| `PostMapper` (entity->DTO, blur, read URLs) | **2** | Implemented; **not registered**, not tested. |
| Analysis (`PostAnalysisService`) | **2** | Complete logic, tested; **cannot run**: needs `IAIClient`, `IBlobStorageService`, `IOrganizationService`, `PostMapper` registered. |
| Publishing (`PostPublishingService`) | **2** (strong) | 72-test suite covers idempotency, concurrency, claims, expiry, tampering, ownership, storage failure. Needs `IBlobStorageService` + registration + the pending migration. |
| Analysis tickets (`AnalysisTicketService`) | **1/2** | Registered (the only service that is). Tested through publishing tests. |
| Ticket single-use claims | **2** | Implemented + tested; table missing in live DB until migration applied. |
| Comments | **4** | Entity, DTOs, controller, `ICommentService`; no service. |
| Saved posts | **4** | Entity + endpoints; logic lives in `IPostService` (unimplemented). |
| Post reports (moderation input) | **4** | Entity + endpoint contract; no service, and **no moderation/admin side at all** (5). |
| Notifications - creation of `PossibleMatch` | **2** | Done inside publish transaction, tested (threshold, cap, preferences, dedupe). |
| Notifications - read/list/unread count | **4** | `INotificationService` only. |
| Notifications - `ReportUpdate` / `Activity` generation | **5** | Types and user preferences exist; nothing creates these notifications (comments and resolve don't). |
| Organizations & clinics | **4** | Entity + DTO + endpoints; no service; **0 rows, no seed data** (the 'nearby organizations' part of the Found flow needs data). |
| Map | **4** | `IMapService` only; DTO has bounds + filters; "server caps result size" is only documented. |
| User profile / account (get, edit, prefs, delete) | **4** | `IUserService` only; `User.Anonymize` exists. |
| File/image storage | **4** | `IBlobStorageService` interface (Azure-flavoured `StorageOptions`); no implementation, no local one. Staged photos under `drafts/`, published under `posts/{postId:N}/{n}.ext`. |
| AI integration | **4** | `IAIClient` + request/result types; no implementation. |
| Housekeeping jobs (drafts cleanup, orphan blob sweep, expired claim deletion) | **5** | Documented in code comments as future work. |
| Rate limiting, logging/metrics, health checks | **5** | None configured (only default logging). |
| HTTP file `Reunio.Api.http` | **3** | Stale: still uses `?page=1` (API is cursor-based) and needs a real Entra token. |

### 4.3 Dependency-injection audit

Registered **[V]** (`Program.cs`): `ReunioDbContext`, JwtBearer + authorization, `MatchingOptions`, `StorageOptions`, controllers, OpenAPI, ProblemDetails, `ApiExceptionHandler`, `IHttpContextAccessor`, CORS (Development), Data Protection, `TimeProvider.System`, `IAnalysisTicketService`.

**Missing registrations (all commented as TODO)**: `ICurrentUserService`, `IPostService`, `IPostAnalysisService`->`PostAnalysisService` (exists), `IPostPublishingService`->`PostPublishingService` (exists), `ICommentService`, `INotificationService`, `IOrganizationService`, `IMapService`, `IUserService`, `PostMapper` (exists), `IBlobStorageService`, `IAIClient`.

Implemented classes that are simply not registered: `PostAnalysisService`, `PostPublishingService`, `PostMapper`.
Interfaces with no implementation at all: `ICurrentUserService`, `IPostService`, `ICommentService`, `INotificationService`, `IOrganizationService`, `IMapService`, `IUserService`, `IBlobStorageService`, `IAIClient` (9).

---

## 5. Mobile implementation status

Audit method: read the app shell, all contexts, services, types, hooks and the key screens (publish flow, details, feed, sign-in, profile edit, organization, map head, notifications); grep for API/mock usage across all of `src/`. I did **not** run the app on a device/emulator **[U]**.

### 5.1 Screens and features

| Area | State | Notes |
|---|---|---|
| Navigation / tabs | **1** | Expo Router; 5 tabs (Home, Map, Publish, Notifications, Account), protected stacks by sign-in state. `typedRoutes` + React Compiler enabled. |
| Home feed, search, filters | **2** (UI) / mock | `useFeed` filters `ReportsContext` mock data in memory; pagination is simulated (`PAGE_SIZE=6`, fake delays). Filter UI is complete; server query mapping is not done. |
| Report details, save, comments, report, resolve | **2** (UI) / mock | All via `ReportsContext` (in-memory; fake `wait()`s). Comments "load more" is client-side slicing. |
| Edit report | **2** (UI) / mock | `updatePost` patches local state. |
| Publish flow (form -> AI results -> publish -> success) | **2** (UI) / mock | `PublishDraftContext` calls `mockAnalyze` (2.2 s delay, client-side scoring) and `publish()` adds a local post. No multipart upload, no `ticket`, no `publishId`, no `isAiAvailable` handling. |
| AI recommendations screen | **2** (UI) / mock | Renders matches, condition report, nearby orgs; localizes by codes (`aiText.ts`). Backend returns plain text + `confidence`; mapping not done (5.3). |
| Map | **2** (UI) / mock | `react-native-maps` + client clustering over mock posts and `organizations` from `data/mock.ts`; `map.web.tsx` fallback. No bounds query. |
| Organizations (card + details) | **2** (UI) / mock | `organization/[id]` reads `organizations` from `data/mock.ts` directly. |
| Notifications | **2** (UI) / mock | `NotificationsContext` over `initialNotifications`; preferences kept in memory only. |
| Account, settings, privacy, my reports, saved | **2** (UI) / mock | Screens derive from mock contexts. **No "delete account" UI** though the backend endpoint exists. Language switch works and persists (AsyncStorage). |
| Authentication | **3** | `auth.ts` implements Entra OAuth code + PKCE, SecureStore session, refresh, and `api.ts` attaches the bearer token. Entra vars not configured (`isAzureConfigured=false`), so the only usable path is `signInAsDemo` (local fake user, **no token**). Backend `ExternalUserId` would use `oid`/`sub`; `auth.ts` reads `oid ?? sub` from the **id token** while the API validates the **access token** - assumption to confirm **[I]**. |
| API client | **3** | `api.ts`: base URL from `EXPO_PUBLIC_API_URL`, token provider, FormData-aware headers, 204 handling. Gaps below. |
| Image upload/handling | **3** | `PhotoPicker` (camera/library, max 4, quality 0.8) keeps local URIs; no multipart builder; mime type/name not captured (backend sniffs signature, so OK). iOS HEIC may be produced by the camera/library **[U]**; backend accepts only JPEG/PNG/WebP. |
| Loading / empty / error states | **1/2** | `LoadingView`, `EmptyState`/`ErrorState`, toasts are in place and used on the main screens. |
| Localization RO/EN | **1** | i18next, device-language detection, saved preference, localized dates/enums/AI codes; `i18n:check` passes (en 359 / ro 366 keys; the difference is Romanian plural forms). |
| Forms and validation | **3** | Only location is mandatory client-side; the backend additionally requires >=1 photo, coordinates, species rules (see 5.3). |

### 5.2 Where mock data is used (to replace)

- `src/data/mock.ts`: `initialPosts`, `initialComments`, `initialNotifications`, `organizations`, `demoUser`.
- `ReportsContext` (posts, comments, save, resolve, update, report) - everything.
- `useFeed` (feed pagination/filtering).
- `NotificationsContext` (list, unread count, mark read, preferences).
- `PublishDraftContext` + `services/mockAI.ts` (analyze, publish).
- `AuthContext.signInAsDemo`.
- `(tabs)/map.tsx` and `organization/[id].tsx` (import `organizations` from the mock file).
- Profile edit (updates local auth state only).

### 5.3 Mobile TypeScript types vs backend DTOs (mismatches)

| # | Mobile | Backend | Impact |
|---|---|---|---|
| 1 | `PagedResult<T> { items, page, pageSize, hasMore }`; services send `?page=` / `pageSize` | `CursorPageDto<T> { items, nextCursor }`; query is `cursor` + `limit` (1-50) | Every list call breaks. Replace with a cursor type; `FeedQuery` loses `page/pageSize`. |
| 2 | `AnimalSpecies = "Dog"\|"Cat"\|"Other"`; form has no "Unknown" | Enum also has `Unknown` (valid for **Found** only; Lost+Unknown is rejected) | Found reports with unknown species can't be expressed; API may return `"Unknown"` which the UI doesn't label. |
| 3 | `PostDetails.color`, `UpdatePostRequest.color`, form "Colour" field | **No color field** anywhere (only `IdentifyingDetails`) | Data loss or a backend schema decision (D1). |
| 4 | `AnalyzePostResponse { analysisId, analysis, matches, nearbyOrganizations, expiresAt }` | `{ ticket, expiresAt, isAiAvailable, analysis, matches, nearbyOrganizations }` | Mobile misses `ticket` (required for publishing with analysis) and `isAiAvailable`; has an `analysisId` the API doesn't expose. |
| 5 | `PostMatch { matchedPostId, matchScore, matchReasons, matchReasonMessages, post }` | `PostMatchDto { post, confidence: Possible\|Likely, reasons }` | Score is intentionally hidden; mobile must use `post.id` and `confidence`; reasons are plain strings (the code-based localization only works for the mock). |
| 6 | `AIAnalysis.disclaimer: string` (required) | No `disclaimer`; has `disclaimerCode` | Make optional; rely on `disclaimerCode` (already supported). |
| 7 | `AppNotification { title, message, content, postId, isRead }` | `NotificationDto { id, type, post, relatedPost, createdAt, readAt }` (no text by design) | Needs a mapper that builds localized text from `type` + posts; `isRead = readAt != null`. |
| 8 | `UpdatePostRequest`: `animalName, species, breed, color, identifyingDetails, description, latitude?, longitude?, locationDescription, incidentAt?` (nullable) | Requires non-null `species, latitude, longitude, incidentAt`; has `isLocationApproximate`; no color | Edit would 400; nullability and fields differ. |
| 9 | `PostSummary.latitude/longitude/incidentAt` nullable | Non-nullable | Harmless (looser), but code carries unnecessary null checks. |
| 10 | `UserSummary` lacks `isDeleted`; `UserProfile.email: string` | `isDeleted: bool`; `email: string?` | Deleted users should show a localized "Deleted user"; email may be null. |
| 11 | No types/services for `GET api/map` (`MapResponseDto`), `users/me`, `notifications` (`unread-count`, `read`, `read-all`), `organizations` | Exist | Services must be written. |
| 12 | `api.ts` reads `body.message ?? body.title` | Backend puts the message in `detail` (`title` is generic: "Bad request") | Users would see "Bad request" instead of the real reason. Also `[ApiController]` model-validation errors arrive as `ValidationProblemDetails.errors`. |
| 13 | `api.ts` does not send `Accept-Language` | Backend picks the AI text language from it (`ro`/`en`) | AI text always English. |
| 14 | Publish form: photos optional, location text *or* coordinates | Backend: >=1 photo, coordinates required, species rules, `IncidentAt` with offset, `PublishId` required | Needs client validation parity and a `publishId` (new GUID per attempt, reused on retry). |
| 15 | `Reunio.Api.http` / docs mention page-based lists | Cursor-based | Docs only. |
| 16 | `locationDescription`: no max length on the input | 200 chars | 400 on long input **[U]** (didn't find a limit in `LocationPicker`). |

What already matches: enums `PostType`, `PostStatus`, `NotificationType`, `ReportReason`, `UrgencyLevel`, `DatePeriod`, `OrganizationType`; `OrganizationSummary`; `Comment`; `NotificationPreferences`; `ReportPostRequest`; `PublishPostResponse`; `PostImage`.

### 5.4 Other mobile findings
- `app.json` has no Google Maps key configuration for `react-native-maps` on Android development builds **[U - works in Expo Go only if bundled key applies]**. Plan for a map decision (free alternatives exist; `map.web.tsx` already shows a fallback).
- No automated tests and no test runner configured (`package.json` has no jest/vitest).
- `expo-doctor` was not run (needs network checks) **[U]**.

---

## 6. AI analysis and matching status

### 6.1 What exists and what it does today

| Component | Status | Local without any paid service? |
|---|---|---|
| `PostFormData` (normalized record), `PostFormRules`, `PhotoRules` (type by magic bytes, size, SHA-256 fingerprint) | Implemented, tested | Yes |
| `AnalysisSession` (+`DescribesExactly` exact form+photo comparison), `AnalysisTicketService` (Data Protection, time-limited, owner-bound, staging-prefix check) | Implemented, tested, registered | Yes |
| `AnalysisTicketClaim` single-use | Implemented, tested; **table pending migration** | Yes (after migration) |
| `PostAnalysisService`: validation -> DB candidate selection (opposite type, Active, not own, bounding box + haversine within 150 km, species wildcard for Unknown, newest 30) -> stage photos under `drafts/` -> AI -> validate/clamp/sanitize -> ticket | Implemented, tested via publish/session tests | Logic yes; **needs `IAIClient`, `IBlobStorageService`, `IOrganizationService`** |
| `PostPublishingService`: replay-first idempotency, revalidation, ticket evaluation, upload to `posts/`, one SQL transaction (post, images, claim, notifications), concurrency handling, staged photo cleanup | Implemented, 72 tests | Logic yes; needs storage + migration + DI |
| Notification generation: only if the claim is won; DB re-validation of candidates (Active, opposite type, not own, author not deleted, preferences on, species compatible, within radius), score >= 0.65, max 5, dedupe via filtered unique index | Implemented, tested | Yes |
| `IAIClient` + `AIAnalysisRequest/Result` | **Interface only** | Needs a provider (local or Azure) |
| Real AI: image similarity, condition observations, multilingual reasons | **Not implemented** | Requires an actual AI provider |

Tickets and expiry **[V by tests]**: expired, tampered, garbage, another user's ticket, changed form or photos, and an already-claimed ticket are all *ignored without failing the publish* (post is published, no notifications). Single use is enforced by the claim primary key across concurrent requests. Publishing without a ticket works. A retry with the same `publishId` returns the same post and the original `analysisApplied` value. The one thing the tests can't show is behavior over real HTTP multipart **[U]**.

Known gaps in this area: no cleanup job for `drafts/`, orphaned `posts/` blobs or expired claims (documented as future work); the `CopyAsync` gateway method is unused (publishing re-uploads from the request); `AnalyzePostRequestDto.Validate` uses `DateTimeOffset.UtcNow` rather than the injected `TimeProvider` (cosmetic).

### 6.2 Recommended local, replaceable AI approach (zero cost)

Keep the architecture exactly as is (`IAIClient` is already the seam and `PostAnalysisService` already treats its output as untrusted). Add a **provider switch by configuration**, e.g. `Ai:Provider = Local | AzureOpenAI`, defaulting to `Local` in Development.

1. **`LocalHeuristicAIClient : IAIClient` (essential).** Deterministic, offline, no dependencies. Scores each candidate from the same signals the mobile `mockAI.ts` already demonstrates, but on the server and on real DB data: species (wildcard for Unknown), breed-token overlap, identifying-details token overlap, distance (haversine), time proximity. Returns `Reasons` as short strings in `request.Language` (`ro`/`en`). For **Found** reports it returns a cautious, clearly-labelled *test-mode* condition report (keyword-based urgency from the description; fixed generic observations; never claims to have analyzed the photo). Because it implements the same contract, the whole flow (analyze -> ticket -> publish -> notification -> mobile) is exercisable with real thresholds (0.45 suggest / 0.65 notify / 0.80 "Likely").
2. **Failure simulation (essential for tests).** A config flag/provider that throws, to exercise `IsAiAvailable=false` end to end. The existing `FakeAIClient` already covers this at unit level.
3. **Optional, free, later:** image similarity via a perceptual hash. Prefer an MIT-licensed imaging library; avoid libraries with commercial-use licensing (check license before adding any package). Only worth it if you want photo-based ranking before Azure.
4. **Optional, free but heavy:** a local vision model through an `OllamaAIClient` behind the same interface. Not needed to finish the workflow.
5. **Later:** `AzureOpenAIClient` (or equivalent) registered when `Ai:Provider = AzureOpenAI`. No change to `PostAnalysisService`, DTOs or the mobile app.

---

## 7. Tests and code quality

### 7.1 Results (executed locally)

| Check | Result |
|---|---|
| `dotnet build backend` | **Success**, 0 errors, 2 warnings (both **NU1903**, pre-existing). |
| `dotnet test backend.Tests` | **72 passed, 0 failed, 0 skipped** (5 s). Tests create/drop temporary `ReunioTests_<guid>` LocalDB databases; none left behind (checked), `Reunio` untouched. |
| Mobile `tsc --noEmit` | **Pass**, no errors. |
| Mobile `expo lint` | **Pass**, no output (no warnings/errors). |
| Mobile `npm run i18n:check` | **Pass** ("OK: no problems"; en 359 / ro 366 keys, 305 referenced). |
| Mobile `expo export --platform android` | **Success** (Hermes bundle 4 MB). Output went to a temp folder outside the repo. |
| Mobile tests | **None exist**; no runner configured. |
| `expo-doctor`, device/emulator run, iOS/Web builds | **Not run [U]**. |

**Pre-existing warnings (not failures):** the NU1903 advisory above; Node `NO_COLOR/FORCE_COLOR` notices during the Expo export (environment noise).

### 7.2 What the backend tests cover (72 tests, 3 files)
- `AnalysisSessionTests`: exact-match semantics of form + photo fingerprints.
- `PostPublishingTests` (largest): idempotent publish, concurrency (same publishId), ownership conflict, storage failure/retry, ticket expiry/tamper/garbage/other user, mismatch detection, candidate re-validation (resolved, notifications off), thresholds and caps, single-use claims across concurrent publications, `AnalysisApplied` on retry, rejection of future dates / Lost+Unknown / non-image / no photos.

### 7.3 Coverage gaps (business rules not covered)
- No tests at all for: `PageCursor`, `GeoMath`, `LanguagePreference`, `PostMapper` (blur/URLs), `ApiExceptionHandler`, DTO validation attributes, `PhotoRules` edge cases beyond publish tests, any controller or HTTP-level behavior (multipart binding, auth, ProblemDetails shape). All services still to be written will need tests.
- Tests use `EnsureCreated()`, so **migrations themselves are untested** (that is how the missing table went unnoticed).
- Tests need a local LocalDB instance (fine locally; CI would need a SQL Server container or similar).
- Coverage percentages were not measured (`coverlet.collector` is referenced but I did not run it).
- Mobile: zero tests; business logic worth covering first: `utils/filters`, `utils/validation`, `utils/cluster`, `i18n/aiText`, response mappers (once written).

---

## 8. Missing functionality and known issues (consolidated)

**Blocking**
1. Pending migration `AddAnalysisTicketClaims` not applied (publish would fail on the live DB).
2. Nine interfaces unimplemented; services not registered in DI.
3. No local authentication; mobile demo user has no token.
4. No local blob storage and no AI provider.
5. Mobile not connected; DTO/type drift (5.3).
6. `dotnet ef` local-tool resolver cache poisoned by a sandbox NuGet path (3.3).

**Important, not blocking**
7. No organization seed data (the Found flow's "nearby organizations", map and details need rows).
8. Design decision pending on `Color` and `Unknown` species (D1/D2 below).
9. `ReportUpdate`/`Activity` notifications are never created, though preferences exist.
10. `api.ts`: error text from `detail`, `Accept-Language`, 401/expired-token handling, ticket/publishId handling, multipart builder.
11. No account deletion UI; notification preferences are not persisted to the API.
12. Repo hygiene: nothing committed; `backend.Tests/bin|obj` not ignored; `mobile/.env` staged; stale `.http`; empty README; leftover `teme_sma/` and `prj/` coursework folders inside the repo (not touched).
13. NU1903 transitive vulnerability.
14. Housekeeping jobs (drafts, orphan blobs, expired claims), rate limiting, health checks, moderation tools.
15. Google Maps key/config for Android development builds not set up **[U]**.
16. HEIC handling on iOS **[U]**.

**Decisions needed from you (before the affected phase)**
- **D1 - Color.** The mobile form has a "Colour" field and the AI mock uses it; the backend has none. Options: (a) add a nullable `Post.Color` (additive migration; preserves the existing mobile design - recommended), or (b) drop `color` from the mobile form/types and rely on `IdentifyingDetails` (no migration, but changes the UI).
- **D2 - Unknown species for Found.** Backend supports it; mobile has no option. Recommended: add an "Unknown" chip for Found reports only (small UI change, no schema change).
- **D3 - Local identity approach.** Recommended: a Development-only token endpoint issuing real JWTs (symmetric dev key) validated by the same JwtBearer pipeline, so `ICurrentUserService` is identical in production; the mobile demo button calls it (use two demo identities to test cross-user matching).
- **D4 - Map provider** for Android dev builds (Google key vs. alternatives) - only when you reach the map phase.

---

## 9. Prioritized implementation roadmap

Each phase lists **Objective - Files - Tasks - Depends on - Verify - Done when**. Phases P0-P9 need **no Azure resource**. Effort tags are rough guesses (S < 0.5 day, M 1-2 days, L 3+ days).

### Phase 0 - Environment and repository hygiene (S) - *essential*
- **Objective:** a reliable toolchain and a safe baseline in git.
- **Files:** `%USERPROFILE%\.dotnet\toolResolverCache\1\dotnet-ef` (user cache, not repo), `backend/Reunio.Api.csproj`, `backend.Tests/.gitignore` (new), `mobile/.gitignore`, `README.md`, `backend/Reunio.Api.http`.
- **Tasks:** fix the stale tool cache (3.3, option 1); pin patched `Microsoft.Bcl.Cryptography`; ignore `backend.Tests/bin|obj`; untrack `mobile/.env` (keep `.env.example`); write a real README (how to run backend, mobile, tests); make a first baseline commit.
- **Depends on:** your approval for the cache change.
- **Verify:** `dotnet ef migrations list` works from `backend/`; build shows no NU1903; `git status` shows no `bin/obj`.
- **Done when:** the commands above work from a fresh terminal and the baseline is committed.

### Phase 1 - Database baseline (S) - *essential*
- **Objective:** local DB matches the code; schema decisions made before data exists.
- **Files:** `backend/Migrations/*`, `backend/Models/Entities/Post.cs`, `ReunioDbContext.cs`, `ValidationLimits.cs` (only if D1(a)).
- **Tasks:** apply `AddAnalysisTicketClaims` (`dotnet ef database update`); if D1(a): add `Post.Color` + one additive migration, update DTOs/mapper later; decide whether Development auto-applies migrations at startup (recommended: yes, Development only).
- **Depends on:** P0, your approval, D1.
- **Verify:** `migrations list` shows nothing pending; `__EFMigrationsHistory` has the expected rows; `has-pending-model-changes` clean; new table present.
- **Done when:** no pending migrations and the model/snapshot/DB agree.

### Phase 2 - Local identity and current user (M) - *essential*
- **Objective:** be able to call the API as a real signed-in user without Entra.
- **Files:** `backend/Program.cs`, new `Services/CurrentUserService.cs`, `Services/UserService.cs` (profile get/update/prefs/delete; image upload deferred to P3), a Development-only dev-auth endpoint, `appsettings.Development.json`, `Reunio.Api.http`.
- **Tasks:** config switch `Auth:Mode` (`Dev` | `Entra`); dev token endpoint (Development only) issuing JWT with `oid`, `name`, `email`; `CurrentUserService` (read `oid`/`sub`, create `User` on first call, handle the unique-index race); `UserService` incl. anonymize flow; register in DI; keep the production JwtBearer path untouched.
- **Depends on:** P1, D3.
- **Verify:** token -> `GET /api/users/me` creates the row and returns the profile; second token -> second user; no token -> 401; dev endpoint absent when not in Development; tests.
- **Done when:** two distinct dev users can call authenticated endpoints.

### Phase 3 - Local image storage (M) - *essential*
- **Objective:** replace Azure Blob with a local implementation behind `IBlobStorageService`.
- **Files:** new `Integrations/Storage/LocalFileBlobStorageService.cs`, `Configuration/StorageOptions.cs` (add `Provider`, `LocalRootPath`, `PublicBaseUrl`), `Program.cs` (static files under `/media`, register `PostMapper` and the service), `.gitignore` (blob folder).
- **Tasks:** upload/copy/delete with path-traversal-safe names; `GetReadUri` returns an absolute URL reachable from the phone/emulator (derive from the request via `IHttpContextAccessor` or `PublicBaseUrl`); optional dev sweeper for `drafts/`; profile-image upload in `UserService`.
- **Depends on:** P2 (for profile image).
- **Verify:** unit tests (round trip, overwrite, delete-missing, traversal rejected); open a returned URL in a browser/emulator.
- **Done when:** a photo uploaded through the API can be fetched by URL.

### Phase 4 - Remaining backend services + DI (L) - *essential*
- **Objective:** every endpoint works against LocalDB.
- **Files:** new `OrganizationService`, `PostService`, `CommentService`, `NotificationService`, `MapService`; `Program.cs`; dev data seeder; tests.
- **Order (by dependency):** `OrganizationService` (needed by analyze; add a Development seeder that loads Romanian NGOs/clinics - port the mobile mock list) -> `PostService` (feed with search/type/species/period/location filters, cursor paging, details, mine, saved, update with `ValidateCrossField`, resolve, save/unsave idempotent, report incl. duplicate/own-post rules) -> `CommentService` -> `NotificationService` -> `MapService` (bounding box, caps, blur applied by `PostMapper`).
- **Depends on:** P1-P3.
- **Verify:** integration tests on the LocalDB fixture per service (ownership 403, not found 404, idempotency, cursor stability, blurred coordinates for non-owners, notification read state); `PageCursor`/`GeoMath` unit tests.
- **Done when:** no controller dependency is unresolved (add a test that builds the host and resolves every controller) and the services' tests pass.

### Phase 5 - Local AI provider (M) - *essential*
- **Objective:** the analyze flow runs end to end without paid AI.
- **Files:** new `Integrations/AI/LocalHeuristicAIClient.cs`, config (`Ai:Provider`), `Program.cs`.
- **Tasks:** implement section 6.2 items 1-2; register by provider; tests for scoring and thresholds.
- **Depends on:** P3, P4 (organizations).
- **Verify:** scripted scenario with two dev users: A publishes Lost, B analyzes a matching Found -> match appears with `Possible/Likely`; B publishes with ticket -> A gets a `PossibleMatch` notification; a non-matching report gets none; AI failure path returns `isAiAvailable=false` and still publishes.
- **Done when:** that scenario passes as an automated API-level test (`WebApplicationFactory` + dev auth).

### Phase 6 - Backend end-to-end hardening (M) - *essential*
- **Objective:** confidence over real HTTP.
- **Tasks:** HTTP tests for multipart binding (enums, `DateTimeOffset`, repeated `photos`), ProblemDetails shape, auth, size limits; refresh `Reunio.Api.http` (cursor paging, dev token); optional hosted services for `drafts/`, orphan and expired-claim cleanup; request logging; health endpoint.
- **Depends on:** P4-P5.
- **Verify:** test suite green; manual `.http` walk-through.
- **Done when:** the full backend flow works from HTTP tests and the `.http` file.

### Phase 7 - Mobile foundation (M) - *essential*
- **Objective:** a correct, typed client; auth working against the dev identity.
- **Files:** `src/types/*`, `src/services/api.ts`, `posts.service.ts`, new `users/notifications/map/organizations` services, `AuthContext.tsx`, `services/auth.ts`, `.env.example`.
- **Tasks:** fix every mismatch in 5.3 (cursor type, `Unknown`, `ticket`/`isAiAvailable`, `PostMatch.confidence`, notification mapper, update DTO, `isDeleted`, nullable email); `api.ts`: read `detail`/validation errors, send `Accept-Language`, 401 handling; multipart builders for analyze/publish (new `publishId` per attempt, reused on retry); demo sign-in -> dev token (two identities); per-platform `EXPO_PUBLIC_API_URL` guidance (emulator `10.0.2.2`, device LAN IP); keep the existing design untouched.
- **Depends on:** P2; contract decisions D1/D2.
- **Verify:** `tsc`, `lint`, `i18n:check`; sign in against the local API and load `GET /api/users/me`.
- **Done when:** the app authenticates against the local API and typed calls succeed.

### Phase 8 - Replace mock data screen by screen (L) - *essential*
Replace the mock-backed contexts/hooks while keeping the UI. Suggested order, each independently shippable:
1. **Feed** (`useFeed` -> `GET /api/posts` cursor, filters mapped to the query).
2. **Report details** (+ save/unsave, comments paging, report, resolve) via `ReportsContext` re-implemented over the API (optimistic save).
3. **Publish flow** (photos -> multipart analyze -> results -> publish with `ticket` + `publishId`; handle `isAiAvailable=false`, expired ticket -> re-analyze, retries).
4. **My reports / Saved / Edit report**.
5. **Notifications** (+ tab badge from `unread-count`, mark read / read-all) and preferences persisted.
6. **Map + organizations** (bounds query, org details).
7. **Account**: edit profile with photo, delete account (new confirm UI), sign-out.
Remove `data/mock.ts`, `mockAI.ts` from production paths (keep behind a dev flag only if useful).
- **Depends on:** P7 plus the relevant backend services.
- **Verify:** per screen manual test on emulator + loading/empty/error states; add unit tests for mappers/utilities.
- **Done when:** no screen imports `data/mock` and the full user journey works on LocalDB.

### Phase 9 - Remaining features and quality (M-L) - *mostly optional*
- **Essential:** `Activity` (comment on your report) and `ReportUpdate` (resolved) notification generation, honoring preferences; basic abuse protection (rate limiting on analyze/publish/comment); mobile test runner (Jest + React Native Testing Library or similar) with tests for utils/mappers; measure backend coverage.
- **Optional:** report moderation view for reviewing `PostReports`; push notifications (the settings screen already says in-app only); photo similarity (6.2 item 3); offline/caching; CI pipeline.
- **Done when:** the notification types are all produced and a minimum regression suite exists on both sides.

### Phase 10 - End-to-end acceptance (M) - *essential*
- **Objective:** prove the product works locally before spending on Azure.
- **Tasks:** written test script with two accounts on two devices/emulators: sign up -> publish Lost -> publish Found with photos -> AI results -> match notification -> open -> comment -> save -> resolve -> edit profile -> language switch -> delete account; fix defects found.
- **Done when:** the script passes on Android (and iOS if available) with zero mock data.

### Phase 11 - Azure integration (separate final phase) - see section 10.

**Essential vs optional summary:** essential = P0-P8, P10, the notification generation and rate limiting in P9; optional = moderation tooling, push, image-similarity AI, offline mode, CI, Ollama.

---

## 10. Deferred Azure integration plan

Nothing here is needed until P10 passes. **Do not create resources before then.** Verify current pricing/free tiers on Azure's pricing pages at that time; I did not research pricing.

| Item | What exists now | What you can test locally | What must change later | When it becomes necessary |
|---|---|---|---|---|
| **Azure SQL Database** | EF Core SqlServer provider (same provider); `EnableRetryOnFailure` already tuned for Azure SQL; `Program.cs` comment notes it | Everything on LocalDB (same SQL dialect, filtered indexes, CHECK constraints) | Connection string via secrets/Key Vault; apply migrations to Azure SQL as a deploy step (generate an idempotent script; don't auto-migrate in production); firewall/identity setup | When the API is deployed (P11 hosting) |
| **Microsoft Entra External ID** | JwtBearer + `AzureAd` config placeholders; mobile `auth.ts` full PKCE implementation, `EXPO_PUBLIC_AZURE_*` variables, redirect `reunio://auth` | Everything *except* real Entra tokens, via the dev identity (P2) which exercises the same JwtBearer path and `ICurrentUserService` | Create tenant + API app registration (scope `access_as_user`) + mobile registration; fill config; confirm the claim used (`oid` vs `sub`) and access-token vs id-token handling; set `Auth:Mode=Entra` | Before any real users/testers outside your machine; can be done before hosting using a tunneled/dev API |
| **Azure Blob Storage** | `IBlobStorageService` contract and `StorageOptions` (containers `post-images`/`profile-images`, `drafts/`, `posts/`, SAS read URLs) | Full flow against the local provider (P3) | `AzureBlobStorageService` (SAS read URIs, copy, delete); container + lifecycle rule deleting `drafts/` after 1 day; keep local provider for dev | When files must survive/scale beyond your PC (deployment) |
| **Azure AI services** (e.g. Azure OpenAI) | `IAIClient` + request/result contracts; the service already sanitizes untrusted output | Entire flow with the local provider (P5) | `AzureOpenAIClient` (image URLs via SAS from Blob; prompt for ro/en output; structured JSON result); content filtering and cost caps; provider switch `Ai:Provider` | **Last** - only if you want real image-based quality; the product works without it |
| **Hosting / deployment** | Nothing (launchSettings binds `0.0.0.0:5000` for dev) | Run locally; test from a phone on the same LAN | App Service/Container Apps; HTTPS; persist Data Protection keys to shared storage (required, otherwise tickets break across instances/restarts); configuration/secrets (Key Vault); Application Insights/health checks; CORS review; CI/CD; mobile builds with EAS and a production `EXPO_PUBLIC_API_URL` | After P10 and after Entra/SQL/Blob decisions |

Suggested Azure order when the time comes: (1) Entra External ID, (2) Azure SQL, (3) Blob Storage, (4) hosting with key-ring persistence, (5) Azure AI. Each step keeps the local provider available via configuration, so development never depends on Azure.

---

## 11. Recommended immediate next task

**Task: "P0 + P1 - make the local environment and database correct", then start P2.** Concretely, once you approve:
1. Remove the stale EF tool resolver cache entry and re-run `dotnet tool restore` from your own terminal (3.3, option 1).
2. Decide D1 (`Color`) and D2 (`Unknown` species).
3. Apply the pending `AddAnalysisTicketClaims` migration (additive; verified safe above), plus the `Color` migration if you choose D1(a).
4. Fix the repo hygiene items (ignore `backend.Tests/bin|obj`, untrack `mobile/.env`, README) and make the baseline commit.
5. Continue directly with Phase 2 (dev identity + `ICurrentUserService` + `UserService` + DI), the first step that makes the API answer a real authenticated request.

**Open questions for you:** D1, D2, D3 (dev identity approach), and whether you want Development to apply migrations automatically on startup.

---

## Appendix A - What I ran (all read-only or isolated)

- Inspected: `sqllocaldb info`, `sys.databases`, `__EFMigrationsHistory`, table row counts, live columns/indexes/CHECK constraints/FKs (read-only `SELECT`s).
- `dotnet build`, `dotnet test`, `dotnet ef dbcontext info | migrations list | has-pending-model-changes | migrations script` (script written to a temp file, **not executed**), `dotnet nuget why`.
- Booted the API on `127.0.0.1:5099`, called `/openapi/v1.json`, `/api/posts`, `/api/users/me`; then stopped it.
- Mobile: `tsc --noEmit`, `expo lint`, `npm run i18n:check`, `expo export --platform android` (to a temp folder).
- Side effects: started the stopped LocalDB instance; rebuilt `backend/bin|obj` and `backend.Tests/bin|obj`; created temp files under `%TEMP%` (`reunio-ef-diag` helper scripts/logs/SQL, `reunio-export` bundle); isolated EF diagnostics used a temporary `DOTNET_CLI_HOME` so your real `.dotnet` cache was not modified. The only file added to the repo is this report.

## Appendix B - Not verified

Running the mobile app on a device/emulator; iOS/Web builds; `expo-doctor`; real multipart HTTP behavior of the controllers; code coverage numbers; whether the committed `mobile/.env` URL is reachable from your emulator/device (value intentionally not read); Entra token claims; Google Maps configuration; HEIC handling; Azure pricing/free tiers.
