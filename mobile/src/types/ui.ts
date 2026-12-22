import type { AnimalSpecies, NotificationType, UrgencyLevel } from "./enums";
import type { DisclaimerCode } from "./ai";
import type { OrganizationSummary } from "./organizations";
import type { PostDetails, PostSummary, UpdatePostRequest } from "./posts";

/**
 * UI / mock models. These keep fields the current screens need that are not
 * backend DTO fields (`color`, nullable draft coordinates, mock AI messages).
 * API request and response types live in the other files under `types/`.
 */

/**
 * A language-independent AI message: the app picks the wording at render time
 * (see `i18n/aiText.ts`), so it follows the selected language even after the result was produced.
 * The mock AI uses these; a real backend returns plain text, which is shown as-is.
 */
export interface AIMessage {
    code: string;
    species?: AnimalSpecies;
}

/** Mock posts may omit coordinates; published API posts always include them. */
export interface AppPostSummary extends Omit<PostSummary, "latitude" | "longitude" | "incidentAt"> {
    latitude: number | null;
    longitude: number | null;
    incidentAt: string | null;
}

/** Mock / local report details. `color` is UI-only; the API stores colour in identifying details. */
export interface AppPostDetails extends Omit<PostDetails, "latitude" | "longitude" | "incidentAt"> {
    color: string | null;
    latitude: number | null;
    longitude: number | null;
    incidentAt: string | null;
}

/** Local edit payload used by the mock ReportsContext. */
export interface AppUpdatePostRequest
    extends Omit<UpdatePostRequest, "latitude" | "longitude" | "incidentAt" | "isLocationApproximate"> {
    color: string | null;
    latitude: number | null;
    longitude: number | null;
    incidentAt: string | null;
    isLocationApproximate?: boolean;
}

/** Mock analysis payload, including localizable message codes. */
export interface AppAIAnalysis {
    observations: string[];
    careRecommendation: string | null;
    urgency: UrgencyLevel | null;
    disclaimer: string;
    observationMessages?: AIMessage[];
    careRecommendationMessage?: AIMessage | null;
    disclaimerCode?: DisclaimerCode | null;
}

/** Mock match payload used by the results screen until it is wired to PostMatchDto. */
export interface AppPostMatch {
    matchedPostId: string;
    matchScore: number;
    matchReasons: string[];
    matchReasonMessages?: AIMessage[];
    post: AppPostSummary;
}

/** Mock analyze response used by the publish flow until it is wired to AnalyzePostResponseDto. */
export interface AppAnalyzePostResponse {
    analysisId: string;
    analysis: AppAIAnalysis | null;
    matches: AppPostMatch[];
    nearbyOrganizations: OrganizationSummary[];
    expiresAt: string;
}

/**
 * Localized notification row for the list UI.
 * Built from the mock `AppNotification` or from the API `Notification` DTO.
 */
export interface NotificationListItem {
    id: string;
    type: NotificationType;
    title: string;
    message: string;
    createdAt: string;
    isRead: boolean;
    /** Report to open. Null when the related report is missing from the payload. */
    targetPostId: string | null;
}
