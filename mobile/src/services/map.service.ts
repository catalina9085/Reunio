// Typed wrappers for the backend map endpoint. Not used by the screens yet.

import { apiRequest, toQueryString } from "./api";
import type { MapQuery, MapResponse } from "../types/map";

export const mapService = {
    /**
     * Markers inside the visible bounding box. Category flags default to true on the server when omitted.
     * Organization `distanceKm` is null because this endpoint has no reference point.
     */
    get: (query: MapQuery) =>
        apiRequest<MapResponse>(`/api/map${toQueryString(query)}`),
};
