import type { MatchConfidence, UrgencyLevel } from "./enums";
import type { OrganizationSummary } from "./organizations";
import type { PostSummary } from "./posts";

/** Disclaimer codes returned by the backend (DisclaimerCode). */
export type DisclaimerCode = "PHOTO_BASED_OBSERVATIONS_ONLY";

/** Mirrors AIAnalysisDto (only returned for Found reports). */
export interface AIAnalysis {
    observations: string[];
    careRecommendation: string | null;
    urgency: UrgencyLevel | null;
    /** Always set by the server; the app shows the localized text for this code. */
    disclaimerCode: DisclaimerCode;
}

/** Mirrors PostMatchDto. */
export interface PostMatch {
    post: PostSummary;
    confidence: MatchConfidence;
    reasons: string[];
}

/** Mirrors AnalyzePostResponseDto. */
export interface AnalyzePostResponse {
    /** Opaque, signed and time-limited. Send it to POST /api/posts to publish. */
    ticket: string;
    expiresAt: string;
    /** False when the AI service failed: there are no suggestions or condition report, but publishing still works. */
    isAiAvailable: boolean;
    /** Condition report. Found reports only; null for Lost reports. */
    analysis: AIAnalysis | null;
    matches: PostMatch[];
    /** NGOs and clinics near the location. Found reports only. */
    nearbyOrganizations: OrganizationSummary[];
}
