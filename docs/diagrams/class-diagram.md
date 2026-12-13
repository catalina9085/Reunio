# Class Diagram: Persistent Entities

```mermaid
classDiagram
    direction LR

    class User {
        +Guid Id
        +string ExternalUserId
        +string DisplayName
        +string? Email
        +string? ProfileImageBlobName
        +bool NotifyPossibleMatches
        +bool NotifyReportUpdates
        +bool NotifyActivity
        +DateTimeOffset CreatedAt
        +DateTimeOffset? DeletedAt
        +bool IsDeleted
        +Anonymize(now)
    }

    class Post {
        +Guid Id
        +Guid AuthorId FK
        +PostType Type
        +AnimalSpecies Species
        +string? AnimalName
        +string? Breed
        +string? IdentifyingDetails
        +string? Description
        +double Latitude
        +double Longitude
        +string? LocationDescription
        +bool IsLocationApproximate
        +DateTimeOffset IncidentAt
        +PostStatus Status
        +DateTimeOffset CreatedAt
        +DateTimeOffset UpdatedAt
        +DateTimeOffset? ResolvedAt
    }

    class PostImage {
        +Guid Id
        +Guid PostId FK
        +string BlobName
        +string ContentType
        +int SortOrder
    }

    class Comment {
        +Guid Id
        +Guid PostId FK
        +Guid AuthorId FK
        +string Text
        +DateTimeOffset CreatedAt
    }

    class SavedPost {
        +Guid UserId PK_FK
        +Guid PostId PK_FK
        +DateTimeOffset SavedAt
    }

    class Notification {
        +Guid Id
        +Guid RecipientId FK
        +NotificationType Type
        +Guid PostId FK
        +Guid? RelatedPostId FK
        +DateTimeOffset CreatedAt
        +DateTimeOffset? ReadAt
        +bool IsRead
    }

    class PostReport {
        +Guid Id
        +Guid PostId FK
        +Guid ReporterId FK
        +ReportReason Reason
        +string? Details
        +DateTimeOffset CreatedAt
    }

    class Organization {
        +Guid Id
        +string Name
        +OrganizationType Type
        +string Address
        +string? City
        +double Latitude
        +double Longitude
        +string? Phone
        +string? Email
        +string? Website
        +string? OpeningHours
        +bool IsActive
    }

    class PostType {
        <<enumeration>>
        Lost
        Found
    }
    class PostStatus {
        <<enumeration>>
        Active
        Resolved
    }
    class AnimalSpecies {
        <<enumeration>>
        Dog
        Cat
        Other
        Unknown
    }
    class NotificationType {
        <<enumeration>>
        PossibleMatch
        ReportUpdate
        Activity
    }
    class ReportReason {
        <<enumeration>>
        IncorrectInformation
        Spam
        InappropriateContent
        Other
    }
    class OrganizationType {
        <<enumeration>>
        NGO
        VeterinaryClinic
    }

    User "1" --> "0..*" Post : authors (AuthorId)
    Post "1" *-- "0..*" PostImage : Images
    Post "1" *-- "0..*" Comment : Comments
    User "1" --> "0..*" Comment : writes (AuthorId)
    User "1" *-- "0..*" SavedPost : bookmarks
    Post "1" *-- "0..*" SavedPost : SavedByUsers
    User "1" *-- "0..*" Notification : receives (RecipientId)
    Notification "0..*" --> "1" Post : about (PostId)
    Notification "0..*" --> "0..1" Post : related match (RelatedPostId)
    Post "1" *-- "0..*" PostReport : Reports
    User "1" --> "0..*" PostReport : reports (ReporterId)

    Post ..> PostType
    Post ..> PostStatus
    Post ..> AnimalSpecies
    Notification ..> NotificationType
    PostReport ..> ReportReason
    Organization ..> OrganizationType
```

## Explanation

The diagram shows the eight persistent entities configured in `ReunioDbContext`, with their foreign keys and multiplicities. It also shows the enums stored as strings in the database. No entity inherits from another.

- A **User** authors posts and comments, bookmarks posts through the **SavedPost** join entity (composite key `UserId + PostId`), receives notifications and files reports.
- A **Post** is a Lost or Found report. Its images, comments, bookmarks and reports are deleted with it (cascade). Users are never hard-deleted. They are anonymized, so the author, commenter and reporter foreign keys are `Restrict`.
- A **Notification** points to the post it is about and, for `PossibleMatch`, to the recipient's own matching report (`RelatedPostId`).
- **Organization** (NGO or veterinary clinic) stands alone. It has no foreign keys to the other entities.
- `PostImage.BlobName` is only a reference to a file in Azure Blob Storage. The image is not stored in SQL.

## What is deliberately not here

AI analysis results, matching candidates and condition reports are **not persistent entities**. They live in `AnalysisSession`, a signed and time-limited ticket (not shown in the diagram). The database also enforces rules not drawn here: a Found post has no name, a Lost post must have a known species, `ResolvedAt` is set exactly when the status is `Resolved`, and each user can report a given post only once.

