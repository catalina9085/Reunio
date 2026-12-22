// Stand-in for POST /api/posts/analyze until the app is linked to the backend.
// The real analysis (image similarity, condition observations, nearby help)
// is done server-side; this only produces a response with the same shape.

import { organizations } from "../data/mock";
import type { PostType, UrgencyLevel } from "../types/enums";
import type { OrganizationSummary } from "../types/organizations";
import type {
    AIMessage,
    AppAIAnalysis,
    AppAnalyzePostResponse,
    AppPostDetails,
    AppPostMatch,
} from "../types/ui";
import { haversineKm } from "../utils/geo";

export interface AnalysisInput {
    type: PostType;
    species: AppPostDetails["species"];
    breed: string | null;
    color: string | null;
    identifyingDetails: string | null;
    description: string | null;
    latitude: number | null;
    longitude: number | null;
    incidentAt: string;
    hasPhoto: boolean;
}

const wait = (ms: number) => new Promise((resolve) => setTimeout(resolve, ms));

// Matches concerning signs in the user's own description, which may be in English or Romanian.
const CONCERN_WORDS =
    /(?:^|[^a-zăâîșțşţ])(?:injur|limp|bleed|blood|wound|hurt|broken|weak|trembl|unresponsive|thin|sick|răni|rani|sâng|sang|șchiop|schiop|bolnav|slăb|slab|tremur|fractur|accidentat|lovit|nemișc|nemisc|suferin)/i;

function words(text: string | null): string[] {
    return (text ?? "")
        .toLowerCase()
        .split(/[^a-zăâîșț]+/i)
        .filter((word) => word.length > 2);
}

function scoreMatch(
    input: AnalysisInput,
    candidate: AppPostDetails
): { score: number; reasons: AIMessage[] } {
    let score = 0;
    const reasons: AIMessage[] = [];

    if (candidate.species === input.species) {
        score += 0.3;
        reasons.push({ code: "sameSpecies", species: candidate.species });
    } else if (input.species !== "Other" && candidate.species !== "Other") {
        return { score: 0, reasons: [] };
    }

    if (
        input.breed &&
        candidate.breed &&
        words(input.breed).some((word) => words(candidate.breed).includes(word))
    ) {
        score += 0.2;
        reasons.push({ code: "similarBreed" });
    }

    if (
        input.color &&
        candidate.color &&
        words(input.color).some((word) => words(candidate.color).includes(word))
    ) {
        score += 0.15;
        reasons.push({ code: "similarColouring" });
    }

    const markings = words(input.identifyingDetails);
    const candidateMarkings = words(candidate.identifyingDetails);
    if (markings.some((word) => candidateMarkings.includes(word))) {
        score += 0.1;
        reasons.push({ code: "overlappingDetails" });
    }

    if (
        input.latitude !== null &&
        input.longitude !== null &&
        candidate.latitude !== null &&
        candidate.longitude !== null
    ) {
        const km = haversineKm(
            input.latitude,
            input.longitude,
            candidate.latitude,
            candidate.longitude
        );

        if (km <= 5) {
            score += 0.25;
            reasons.push({ code: "veryClose" });
        } else if (km <= 30) {
            score += 0.12;
            reasons.push({ code: "sameArea" });
        }
    }

    const daysApart =
        Math.abs(
            new Date(input.incidentAt).getTime() -
                new Date(candidate.incidentAt ?? candidate.createdAt).getTime()
        ) /
        (24 * 60 * 60 * 1000);

    if (daysApart <= 3) {
        score += 0.1;
        reasons.push({ code: "similarTimeframe" });
    }

    return { score: Math.min(score, 0.98), reasons };
}

function buildAnalysis(input: AnalysisInput): AppAIAnalysis {
    const concerning = CONCERN_WORDS.test(
        `${input.description ?? ""} ${input.identifyingDetails ?? ""}`
    );

    const urgency: UrgencyLevel = concerning ? "High" : "Low";

    // Language-independent codes: the results screen translates them, so the text
    // follows the selected language even if it is changed after the analysis.
    const observationMessages: AIMessage[] = input.hasPhoto
        ? [
              { code: "alertStanding" },
              { code: "coatClean" },
              { code: "noVisibleWounds" },
          ]
        : [{ code: "noPhoto" }];

    if (concerning) {
        observationMessages.push({ code: "concerningDescription" });
    }

    return {
        observations: [],
        observationMessages,
        urgency,
        careRecommendation: null,
        careRecommendationMessage: { code: concerning ? "concerning" : "routine" },
        disclaimer: "",
        disclaimerCode: "PHOTO_BASED_OBSERVATIONS_ONLY",
    };
}

function nearbyOrganizations(
    latitude: number | null,
    longitude: number | null
): OrganizationSummary[] {
    if (latitude === null || longitude === null) return [];

    return organizations
        .map((organization) => ({
            ...organization,
            distanceKm: haversineKm(
                latitude,
                longitude,
                organization.latitude,
                organization.longitude
            ),
        }))
        .filter((organization) => organization.distanceKm <= 60)
        .sort((a, b) => a.distanceKm - b.distanceKm)
        .slice(0, 5);
}

export async function mockAnalyze(
    input: AnalysisInput,
    posts: AppPostDetails[]
): Promise<AppAnalyzePostResponse> {
    await wait(2200);

    const oppositeType: PostType = input.type === "Lost" ? "Found" : "Lost";

    const matches: AppPostMatch[] = posts
        .filter(
            (post) => post.type === oppositeType && post.status === "Active"
        )
        .map((post) => ({ post, ...scoreMatch(input, post) }))
        .filter((entry) => entry.score >= 0.45)
        .sort((a, b) => b.score - a.score)
        .slice(0, 5)
        .map((entry) => ({
            matchedPostId: entry.post.id,
            matchScore: entry.score,
            matchReasons: [],
            matchReasonMessages: entry.reasons,
            post: entry.post,
        }));

    return {
        analysisId: `analysis-${Date.now()}`,
        analysis: input.type === "Found" ? buildAnalysis(input) : null,
        matches,
        nearbyOrganizations:
            input.type === "Found"
                ? nearbyOrganizations(input.latitude, input.longitude)
                : [],
        expiresAt: new Date(Date.now() + 24 * 60 * 60 * 1000).toISOString(),
    };
}
