# Activity Diagram: Publishing a Report

```mermaid
flowchart TD
    Start([Start]) --> Auth{Signed in?}
    Auth -- No --> SignIn[Sign in / register]
    SignIn --> Auth
    Auth -- Yes --> Choose[Select report type: Lost or Found]

    Choose --> Details[Enter animal details:<br/>species, breed, identifying details,<br/>description, location, date and time<br/>Lost only: animal name]
    Details --> Photos[Add photos<br/>at least 1, at most 4]
    Photos --> ClientOk{Form valid?}
    ClientOk -- No --> Details

    ClientOk -- Yes --> Submit[Submit for AI analysis<br/>POST /api/posts/analyze]
    Submit --> ServerOk{Server validation<br/>and photo upload OK?}
    ServerOk -- No --> Err1[Show error]
    Err1 --> Details

    ServerOk -- Yes --> Cand[Server finds candidate reports<br/>opposite type, active, within radius,<br/>compatible species]
    Cand --> NeedAI{Found report<br/>or candidates exist?}
    NeedAI -- No --> NoAI[No AI call:<br/>no suggestions]
    NeedAI -- Yes --> CallAI[Call AI service]
    CallAI --> AiOk{AI available?}
    AiOk -- No --> NoAI
    AiOk -- Yes --> Results[Receive analysis results<br/>and signed analysis ticket]
    NoAI --> Results

    Results --> Type{Report type}
    Type -- Found --> Cond[Show AI condition description,<br/>care recommendation, urgency<br/>and nearby NGOs / clinics]
    Type -- Lost --> Matches
    Cond --> Matches[Show matching suggestions<br/>Possible / Likely, with reasons]

    Matches --> Review{User decision}
    Review -- Open a suggested report --> View[View that report]
    View --> Review
    Review -- Go back and edit --> Details
    Review -- Cancel --> Cancelled([End: nothing published])
    Review -- Publish --> Pub[Publish<br/>POST /api/posts with ticket]

    Pub --> TicketOk{Ticket valid<br/>and not expired?}
    TicketOk -- No --> Expired[Show error:<br/>analyze again]
    Expired --> Details
    TicketOk -- Yes --> Save[Copy photos to final storage<br/>save post, images and<br/>possible-match notifications]
    Save --> SaveOk{Saved?}
    SaveOk -- No --> Err2[Show error, user can retry]
    Err2 --> Pub
    SaveOk -- Yes --> Done([End: report published])
```

## Explanation

This diagram follows the actual publishing workflow, a two-step process:

1. **Analyze.** The app sends the form and photos to `POST /api/posts/analyze`. The server validates them and stores the photos temporarily under `drafts/`. It then looks up candidate reports in the database. For a **Found** report it always calls the AI. For a **Lost** report it calls the AI only when candidates exist. Publishing does not depend on the AI. If the AI fails, the user gets no suggestions and can still publish. The response contains a signed, time-limited **analysis ticket**. Nothing is saved in the database at this point.
2. **Publish.** The app sends the ticket to `POST /api/posts`. The server re-validates the ticket and the form, moves the photos to their final location and saves the post, its images and notifications in one transaction. Publishing the same ticket twice returns the existing post.

Notifications go to the authors of the matched reports. They are created only if the match score is high enough and the author has enabled match notifications.

## Implementation notes

- The mobile screens follow this flow (`publish` → `new-report/form` → `new-report/results` → `new-report/success`). The app currently runs the analysis step on **mock data** (`mockAnalyze`), not the real API.
- The backend has no real AI client yet (`IAIClient` is only an interface). The AI branch in the diagram describes what the backend code is designed to do.
- The "Cancel" branch is an app navigation action. Nothing is deleted explicitly, and staged photos expire through the `drafts/` lifecycle rule.
