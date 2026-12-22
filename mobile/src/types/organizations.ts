import type { OrganizationType } from "./enums";

/** Mirrors NearbyOrganizationsQueryDto. The nearby endpoint returns a bare array, not a cursor page. */
export interface NearbyOrganizationsQuery {
    latitude: number;
    longitude: number;
    radiusKm?: number;
    type?: OrganizationType;
    limit?: number;
}

/** Mirrors OrganizationSummaryDto. */
export interface OrganizationSummary {
    id: string;
    name: string;
    type: OrganizationType;
    address: string;
    latitude: number;
    longitude: number;
    phone: string | null;
    website: string | null;
    openingHours: string | null;
    distanceKm: number | null;
}
