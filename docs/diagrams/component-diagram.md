# Component Diagram

Legend: solid green = implemented in the repository, yellow = interface or contract only (no implementation or registration yet), blue = mocked in the mobile app, grey dashed = planned or external.

```mermaid
flowchart TB
    subgraph CLIENT["Mobile Application (React Native, Expo, TypeScript)"]
        UI["Screens and components<br/>(Expo Router)"]
        CTX["State contexts<br/>Auth, Reports, Notifications, PublishDraft"]
        SVC["Service layer<br/>api.ts (fetch), auth.ts (expo-auth-session)"]
        MOCK["Mock data and mockAI<br/>(data/mock.ts, services/mockAI.ts)"]
        UI --> CTX
        CTX --> SVC
        CTX --> MOCK
    end

    subgraph SERVER["ASP.NET Core REST API (.NET)"]
        AUTHMW["JWT Bearer authentication<br/>and authorization"]
        CTRL["Controllers<br/>Posts, Comments, Map, Notifications,<br/>Organizations, Users"]
        subgraph APPSVC["Application services"]
            ANALYSIS["PostAnalysisService"]
            PUBLISH["PostPublishingService"]
            TICKET["AnalysisTicketService<br/>(ASP.NET Data Protection)"]
            RULES["Validation rules<br/>PostFormRules, PhotoRules"]
            OTHER["PostService, CommentService,<br/>NotificationService, OrganizationService,<br/>MapService, UserService, CurrentUserService"]
        end
        EF["Entity Framework Core<br/>ReunioDbContext + Migrations"]
        BLOBIF["IBlobStorageService"]
        AIIF["IAIClient"]

        AUTHMW --> CTRL
        CTRL --> ANALYSIS
        CTRL --> PUBLISH
        CTRL --> OTHER
        ANALYSIS --> RULES
        PUBLISH --> RULES
        ANALYSIS --> TICKET
        PUBLISH --> TICKET
        ANALYSIS --> EF
        PUBLISH --> EF
        OTHER --> EF
        ANALYSIS --> BLOBIF
        PUBLISH --> BLOBIF
        ANALYSIS --> AIIF
    end

    ENTRA["Microsoft Entra External ID<br/>(identity provider)"]
    SQL[("SQL Server / Azure SQL Database")]
    BLOB["Azure Blob Storage<br/>containers: post-images, profile-images"]
    AI["AI service<br/>(provider not chosen;<br/>Azure OpenAI is mentioned in a comment)"]

    SVC -- "HTTPS REST + Bearer token" --> AUTHMW
    SVC -- "OAuth 2.0 / OIDC sign-in" --> ENTRA
    AUTHMW -- "validates tokens (authority, audience)" --> ENTRA
    EF -- "SQL (retry on failure)" --> SQL
    BLOBIF -.-> BLOB
    AIIF -.-> AI

    classDef done fill:#d4edda,stroke:#2e7d32,color:#000
    classDef iface fill:#fff3cd,stroke:#b8860b,color:#000
    classDef mock fill:#d6e9f8,stroke:#1565c0,color:#000
    classDef planned fill:#eeeeee,stroke:#757575,stroke-dasharray: 5 5,color:#000

    class UI,CTX,SVC,AUTHMW,CTRL,ANALYSIS,PUBLISH,TICKET,RULES,EF,SQL done
    class OTHER,BLOBIF,AIIF iface
    class MOCK mock
    class ENTRA,BLOB,AI planned
```

## Explanation

- The **mobile app** talks to the **REST API** over HTTPS with a bearer token issued by **Microsoft Entra External ID**. The API validates the token with the JWT Bearer middleware.
- The **controllers** delegate to **application services**. The publishing flow is built from `PostAnalysisService`, `PostPublishingService` and `AnalysisTicketService`. The ticket service keeps temporary AI results in a signed token instead of the database.
- **Entity Framework Core** maps the entities to SQL Server / Azure SQL. A migration (`InitialCreate`) exists, and the connection has retry-on-failure enabled.
- The services reach **Blob Storage** and the **AI service** only through the interfaces `IBlobStorageService` and `IAIClient`, so providers can be swapped.

## Implementation status

| Component | Status |
|---|---|
| Controllers, DbContext, entities, migration, validation rules | Implemented |
| `PostAnalysisService`, `PostPublishingService`, `AnalysisTicketService` | Implemented, but `PostAnalysisService` and `PostPublishingService` are not registered in `Program.cs` yet |
| Other services (`PostService`, `CommentService`, `NotificationService`, `OrganizationService`, `MapService`, `UserService`, `CurrentUserService`) | Interface only. Their registrations are commented TODOs |
| `IBlobStorageService` to Azure Blob Storage | Interface and configuration only. No Azure SDK implementation |
| `IAIClient` to an AI provider | Interface and DTOs only. No provider chosen or implemented |
| Entra External ID | API side is configured and the mobile sign-in code exists. Tenant values are placeholders, and a demo account is used when they are empty |
| Mobile app data | Screens run on **mock data**. `api.ts` has a real `fetch` client, but the posts, reports, notifications and AI analysis flows do not use it yet |
| Push notifications | Not present |
