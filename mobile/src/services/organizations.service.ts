// Typed wrappers for the backend organization endpoints. Not used by the screens yet.

import { apiRequest, toQueryString } from "./api";
import type { NearbyOrganizationsQuery, OrganizationSummary } from "../types/organizations";

export const organizationsService = {
    /** Bare array, not a cursor page. `radiusKm` defaults to 50 and `limit` to 10 on the server. */
    nearby: (query: NearbyOrganizationsQuery) =>
        apiRequest<OrganizationSummary[]>(
            `/api/organizations/nearby${toQueryString(query)}`
        ),

    details: (id: string) =>
        apiRequest<OrganizationSummary>(`/api/organizations/${id}`),
};
