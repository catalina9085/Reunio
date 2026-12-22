// Typed wrappers for the backend organization endpoints.
// Real sessions use details (and nearby when a point + radius list is needed). Demo mode stays on mock data.

import { apiRequest, toQueryString } from "./api";
import type { NearbyOrganizationsQuery, OrganizationSummary } from "../types/organizations";

export const organizationsService = {
    /** Bare array, not a cursor page. `radiusKm` defaults to 50 and `limit` to 10 on the server. */
    nearby: (query: NearbyOrganizationsQuery, signal?: AbortSignal) =>
        apiRequest<OrganizationSummary[]>(
            `/api/organizations/nearby${toQueryString(query)}`,
            { signal }
        ),

    details: (id: string, signal?: AbortSignal) =>
        apiRequest<OrganizationSummary>(`/api/organizations/${id}`, { signal }),
};
