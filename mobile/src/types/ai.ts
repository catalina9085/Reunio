import type { AnimalSpecies, UrgencyLevel } from "./enums";
import type { OrganizationSummary } from "./organizations";
import type { PostSummary } from "./posts";

/**
 * A language-independent AI message: the app picks the wording at render time
 * (see `i18n/aiText.ts`), so it follows the selected language even after the result was produced.
 * The mock AI uses these; a real backend can keep returning plain text, which is shown as-is.
 */
export interface AIMessage {
    code: string;
    species?: AnimalSpecies;
}

/** Disclaimer codes returned by the backend (DisclaimerCode). */
export type DisclaimerCode = "PHOTO_BASED_OBSERVATIONS_ONLY";

/** Mirrors AIAnalysisDto (only returned for Found reports). */
export interface AIAnalysis {
    observations: string[];
    careRecommendation: string | null;
    urgency: UrgencyLevel | null;
    disclaimer: string;
    /** Localizable counterparts of the text fields above. When present they take priority. */
    observationMessages?: AIMessage[];
    careRecommendationMessage?: AIMessage | null;
    disclaimerCode?: DisclaimerCode | null;
}

/** Mirrors PostMatchDto. */
export interface PostMatch {
    matchedPostId: string;
    matchScore: number;
    matchReasons: string[];
    /** Localizable counterpart of `matchReasons`. When present it takes priority. */
    matchReasonMessages?: AIMessage[];
    post: PostSummary;
}

/** Mirrors AnalyzePostResponseDto. */
export interface AnalyzePostResponse {
    analysisId: string;
    analysis: AIAnalysis | null;
    matches: PostMatch[];
    nearbyOrganizations: OrganizationSummary[];
    expiresAt: string;
}
