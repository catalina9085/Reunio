import type { AnimalSpecies, DatePeriod } from "./enums";
import type { OrganizationSummary } from "./organizations";
import type { PostSummary } from "./posts";

/** Mirrors MapQueryDto. */
export interface MapQuery {
    minLatitude: number;
    maxLatitude: number;
    minLongitude: number;
    maxLongitude: number;
    includeLost?: boolean;
    includeFound?: boolean;
    includeNgos?: boolean;
    includeClinics?: boolean;
    species?: AnimalSpecies;
    period?: DatePeriod;
}

/** Mirrors MapResponseDto. Clustering is the client's job. */
export interface MapResponse {
    posts: PostSummary[];
    organizations: OrganizationSummary[];
}
