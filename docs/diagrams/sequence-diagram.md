# Sequence Diagram: Publishing a Report

Legend: **[IMPLEMENTED]** means the code exists in the repository. **[INTERFACE ONLY]** means the contract exists but no implementation is registered. **[MOCK]** means the mobile app simulates the step locally.

```mermaid
sequenceDiagram
    autonumber
    actor U as Registered User
    participant M as Mobile App (Expo)
    participant E as Microsoft Entra External ID
    participant API as ASP.NET Core API<br/>(PostsController)
    participant PA as PostAnalysisService
    participant BS as Blob Storage<br/>[INTERFACE ONLY]
    participant DB as SQL Database (EF Core)
    participant AI as AI Service<br/>[INTERFACE ONLY]
    participant TK as AnalysisTicketService
    participant PP as PostPublishingService

    Note over M,E: Authentication (sign-in code exists in the app;<br/>demo account used when Azure is not configured)
    U->>M: Sign in
    M->>E: Authorization code flow (PKCE)
    E-->>M: Access token (JWT)

    Note over U,M: Step 1: Analyze
    U->>M: Choose type, fill form, add photos
    Note right of M: [MOCK] The app currently calls mockAnalyze()<br/>instead of the endpoint below
    M->>API: POST /api/posts/analyze (multipart, Bearer token)
    API->>API: Validate JWT (Entra authority and audience)
    API->>PA: AnalyzeAsync(userId, language, form, photos)
    PA->>PA: Validate form and photos
    PA->>DB: Query candidate posts (opposite type, Active, within radius)
    DB-->>PA: Candidate posts
    PA->>BS: Upload photos to drafts/ (staging)
    BS-->>PA: Staged blob names

    alt Found report, or Lost report with candidates
        PA->>BS: Create temporary read URLs
        PA->>AI: AnalyzeAsync(form, photo URLs, candidates)
        alt AI responds
            AI-->>PA: Matches with scores and (Found) condition report
            PA->>PA: Keep only known candidate ids, clamp scores, sanitize text
        else AI fails
            PA->>PA: Log warning, continue without suggestions (IsAiAvailable = false)
        end
    end

    PA->>TK: Issue(session: form, staged photos, matches)
    TK-->>PA: Signed, time-limited ticket (Data Protection)
    opt Found report
        PA->>DB: Query nearby NGOs and clinics
        DB-->>PA: Organizations
    end
    PA-->>API: AnalyzePostResponseDto
    API-->>M: 200 ticket, expiry, matches, condition, nearby organizations
    M-->>U: Show suggestions and condition description

    Note over U,M: Step 2: Publish
    U->>M: Confirm and publish
    M->>API: POST /api/posts (ticket, Bearer token)
    API->>PP: PublishAsync(userId, request)
    PP->>TK: Read(ticket, userId)
    TK-->>PP: Session (rejected if tampered, expired or another user)
    PP->>PP: Re-validate form and photos
    PP->>DB: Does a post with this analysis id already exist?
    DB-->>PP: No

    PP->>BS: Copy drafts/... to posts/{postId}/{n}.ext
    BS-->>PP: Copied

    PP->>DB: Re-validate match candidates
    DB-->>PP: Eligible posts
    PP->>DB: BEGIN TRANSACTION
    PP->>DB: INSERT Post and PostImages
    PP->>DB: INSERT Notifications (PossibleMatch)
    PP->>DB: COMMIT
    DB-->>PP: Saved
    PP->>BS: Delete staged drafts/ photos (best effort)
    PP-->>API: PublishPostResponseDto
    API-->>M: 200 postId, type, status
    M-->>U: Success screen

    Note over DB,U: Notifications are stored in the database.<br/>Recipients read them via GET /api/notifications.
```

## Explanation

The diagram shows the two-request publishing flow.

1. **Authentication.** The user signs in with Microsoft Entra External ID. The API validates the JWT bearer token on every request.
2. **Analyze.** The API validates the form and photos and finds candidate reports in the database. It stages the photos in Blob Storage under `drafts/` and, when applicable, asks the AI for matches and, for Found reports, a condition description. The AI output is treated as untrusted and is filtered. The results go into a signed **analysis ticket** and are not stored in SQL.
3. **Publish.** The API verifies the ticket and re-validates everything. It then moves the photos to their permanent path and writes the post, images and notifications in one transaction. Afterwards it removes the staged photos.

## Implementation notes

- **Notification Service:** publishing inserts `Notification` rows directly inside the publish transaction. `INotificationService` is used only for reading and marking notifications, so it is not a participant here. There is no push-notification integration.
- **Not implemented:** `IBlobStorageService` and `IAIClient` have no concrete classes. The services are written against them, but none are registered in `Program.cs` (the registrations are commented as TODO). `ICurrentUserService`, which maps the token to the internal user id, is also unimplemented.
- **Mock:** the mobile app currently performs analysis and publishing against local mock data (`mockAI.ts`, `ReportsContext`), not the real API.
- **Planned AI provider:** a comment in `Program.cs` names `AzureOpenAIClient`, which does not exist yet.
