# Use Case Diagram

Mermaid has no native UML use case notation, so this diagram uses a flowchart. Actors are stadium shapes, use cases are ovals, and each group is a subgraph.

```mermaid
flowchart LR
    Guest(["Guest<br/>(unauthenticated)"])
    User(["Registered User<br/>(authenticated)"])

    User -. "inherits all Guest use cases" .-> Guest

    subgraph AUTH["Authentication"]
        UC_REG(("Register / Log in<br/>(Microsoft Entra External ID)"))
    end

    subgraph BROWSE["Browsing and discovery"]
        UC_BROWSE(("Browse public reports"))
        UC_SEARCH(("Search reports"))
        UC_FILTER(("Filter reports"))
        UC_DETAILS(("View report details"))
        UC_MAP(("View animal locations on map"))
        UC_ORG(("View nearby NGOs and<br/>veterinary clinics"))
    end

    subgraph PUBLISH["Publishing"]
        UC_PUB(("Publish Lost / Found report"))
        UC_AI(("Run AI analysis"))
        UC_MATCH(("View AI matching suggestions"))
        UC_COND(("View AI condition description<br/>(Found reports only)"))
        UC_MANAGE(("Edit own report /<br/>mark as resolved"))
        UC_REPORT(("Report inappropriate post"))
    end

    subgraph SOCIAL["Interaction"]
        UC_SAVE(("Save / unsave reports"))
        UC_COMMENT(("Comment on reports"))
        UC_NOTIF(("Receive and read notifications"))
    end

    subgraph PROFILE["Profile"]
        UC_PROFILE(("Manage profile"))
        UC_PREFS(("Set notification preferences"))
        UC_MINE(("View my reports"))
        UC_DELETE(("Delete (anonymize) account"))
    end

    Guest --- UC_REG
    Guest --- UC_BROWSE
    Guest --- UC_SEARCH
    Guest --- UC_FILTER
    Guest --- UC_DETAILS
    Guest --- UC_MAP
    Guest --- UC_ORG

    User --- UC_PUB
    User --- UC_MANAGE
    User --- UC_REPORT
    User --- UC_SAVE
    User --- UC_COMMENT
    User --- UC_NOTIF
    User --- UC_PROFILE
    User --- UC_MINE

    UC_PUB -. "«include»" .-> UC_AI
    UC_AI -. "«include»" .-> UC_MATCH
    UC_COND -. "«extend» (Found only)" .-> UC_AI
    UC_PROFILE -. "«include»" .-> UC_PREFS
    UC_PROFILE -. "«extend»" .-> UC_DELETE
    UC_SEARCH -. "«extend»" .-> UC_BROWSE
    UC_FILTER -. "«extend»" .-> UC_BROWSE
```

## Explanation

- Reunio has exactly two roles. A **Guest** can browse, search, filter, view report details and the map, and view nearby organizations. A guest can also register or log in.
- A **Registered User** inherits every Guest use case and adds publishing, saving, commenting, notifications, profile management and managing their own reports.
- Publishing always includes the AI analysis step. AI matching suggestions are shown for both report types. The condition description and care recommendation are produced only for **Found** reports.
- Authentication uses Microsoft Entra External ID. The mobile app has the sign-in code (`expo-auth-session`), but a demo account is used when the Azure settings are empty.

## Implementation notes

- **Delete report:** the backend has no endpoint to permanently delete a post. It only has `PUT /api/posts/{id}` (edit) and `POST /api/posts/{id}/resolve`. The code comments say posts are resolved, not deleted, in v1. The diagram therefore shows "Edit / mark as resolved", not "Delete".
- **Delete account:** `DELETE /api/users/me` exists and anonymizes the user (`User.Anonymize`).
- **Guest access:** the mobile app lets guests browse using local mock data. The API currently has a fallback policy that requires authentication, and no endpoint has `[AllowAnonymous]`. Guest browsing against the real API is not implemented yet.
- **Report a post:** `POST /api/posts/{id}/report` and the `PostReport` entity exist on the backend.
