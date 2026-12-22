// Typed wrappers for the backend map endpoint. Real map sessions call this; demo mode stays on mock data.

import { apiRequest, toQueryString } from "./api";
import type { MapQuery, MapResponse } from "../types/map";

export const mapService = {
    /**
     * Markers inside the visible bounding box. Category flags default to true on the server when omitted.
     * Organization `distanceKm` is null because this endpoint has no reference point.
     */
    get: (query: MapQuery, signal?: AbortSignal) =>
        apiRequest<MapResponse>(`/api/map${toQueryString(query)}`, { signal }),
};
