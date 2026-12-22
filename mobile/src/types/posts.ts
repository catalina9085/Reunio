import type {
    AnimalSpecies,
    DatePeriod,
    PostStatus,
    PostType,
    ReportReason,
} from "./enums";
import type { CursorQuery } from "./common";

/** Mirrors UserSummaryDto. */
export interface UserSummary {
    id: string;
    displayName: string;
    profileImageUrl: string | null;
    isDeleted: boolean;
}

/** Mirrors PostImageDto. */
export interface PostImage {
    id: string;
    url: string;
    sortOrder: number;
}

/** Mirrors PostSummaryDto. */
export interface PostSummary {
    id: string;
    type: PostType;
    status: PostStatus;
    species: AnimalSpecies;
    animalName: string | null;
    breed: string | null;
    shortDescription: string;
    locationDescription: string | null;
    latitude: number;
    longitude: number;
    isLocationApproximate: boolean;
    incidentAt: string;
    mainImageUrl: string | null;
    author: UserSummary;
    createdAt: string;
    isSaved: boolean;
}

/** Mirrors PostDetailsDto. */
export interface PostDetails extends PostSummary {
    identifyingDetails: string | null;
    description: string | null;
    images: PostImage[];
    updatedAt: string;
    resolvedAt: string | null;
    isOwner: boolean;
    commentCount: number;
}

/** Mirrors PostFeedQueryDto. */
export interface PostFeedQuery extends CursorQuery {
    search?: string;
    type?: PostType;
    species?: AnimalSpecies;
    period?: DatePeriod;
    location?: string;
}

/**
 * Mirrors AnalyzePostRequestDto. Sent as multipart/form-data with `photos` file parts.
 * Colour belongs in `identifyingDetails`; the API has no `color` field.
 */
export interface AnalyzePostRequest {
    type: PostType;
    species: AnimalSpecies;
    animalName?: string | null;
    breed?: string | null;
    identifyingDetails?: string | null;
    description?: string | null;
    latitude: number;
    longitude: number;
    locationDescription?: string | null;
    incidentAt: string;
    isLocationApproximate?: boolean;
}

/** Mirrors UpdatePostRequestDto. */
export interface UpdatePostRequest {
    species: AnimalSpecies;
    animalName: string | null;
    breed: string | null;
    identifyingDetails: string | null;
    description: string | null;
    latitude: number;
    longitude: number;
    locationDescription: string | null;
    incidentAt: string;
    isLocationApproximate: boolean;
}

/** Mirrors ReportPostRequestDto. */
export interface ReportPostRequest {
    reason: ReportReason;
    details: string | null;
}

/**
 * The publish-specific fields of PublishPostRequestDto. The request is multipart/form-data: these
 * fields + the same report fields as the analyze step + the "photos" file parts (at least one).
 */
export interface PublishPostRequest {
    /** New GUID per publish attempt; reuse it when retrying the same attempt (idempotency). Becomes the post id. */
    publishId: string;
    /** Optional ticket from /api/posts/analyze. Ignored by the server unless it matches the exact form and photos. */
    ticket?: string | null;
}

/** Mirrors PublishPostResponseDto. */
export interface PublishPostResponse {
    postId: string;
    type: PostType;
    status: PostStatus;
    createdAt: string;
    /** True only when the AI analysis was actually applied to this post (a retry returns the original value). */
    analysisApplied: boolean;
}
