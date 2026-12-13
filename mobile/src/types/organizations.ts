import type { OrganizationType } from "./enums";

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
