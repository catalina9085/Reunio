import type {
    AnimalSpecies,
    PostStatus,
    PostType,
    ReportReason,
} from "./enums";

export interface UserSummary {
    id: string;
    displayName: string;
    profileImageUrl: string | null;
}

export interface PostImage {
    id: string;
    url: string;
    sortOrder: number;
}

/** Mirrors PostSummaryDto. Everything a ReportCard needs. */
export interface PostSummary {
    id: string;
    type: PostType;
    status: PostStatus;
    animalName: string | null;
    species: AnimalSpecies;
    breed: string | null;
    shortDescription: string;
    locationDescription: string | null;
    latitude: number | null;
    longitude: number | null;
    isLocationApproximate: boolean;
    incidentAt: string | null;
    mainImageUrl: string | null;
    author: UserSummary;
    createdAt: string;
    isSaved: boolean;
}

/** Mirrors PostDetailsDto. */
export interface PostDetails extends PostSummary {
    color: string | null;
    identifyingDetails: string | null;
    description: string | null;
    images: PostImage[];
    updatedAt: string;
    resolvedAt: string | null;
    isOwner: boolean;
    commentCount: number;
}

/** Mirrors UpdatePostRequestDto. */
export interface UpdatePostRequest {
    animalName: string | null;
    species: AnimalSpecies;
    breed: string | null;
    color: string | null;
    identifyingDetails: string | null;
    description: string | null;
    latitude: number | null;
    longitude: number | null;
    locationDescription: string | null;
    incidentAt: string | null;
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

/** Mirrors PagedResultDto<T>. */
export interface PagedResult<T> {
    items: T[];
    page: number;
    pageSize: number;
    hasMore: boolean;
}
