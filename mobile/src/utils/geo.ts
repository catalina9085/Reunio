export interface Region {
    latitude: number;
    longitude: number;
    latitudeDelta: number;
    longitudeDelta: number;
}

export const ROMANIA_REGION: Region = {
    latitude: 45.9432,
    longitude: 24.9668,
    latitudeDelta: 8.2,
    longitudeDelta: 10.5,
};

export function haversineKm(
    aLat: number,
    aLng: number,
    bLat: number,
    bLng: number
): number {
    const toRad = (value: number) => (value * Math.PI) / 180;
    const earthRadiusKm = 6371;
    const dLat = toRad(bLat - aLat);
    const dLng = toRad(bLng - aLng);

    const h =
        Math.sin(dLat / 2) ** 2 +
        Math.cos(toRad(aLat)) * Math.cos(toRad(bLat)) * Math.sin(dLng / 2) ** 2;

    return 2 * earthRadiusKm * Math.asin(Math.sqrt(h));
}

export function regionContains(
    region: Region,
    latitude: number,
    longitude: number
): boolean {
    return (
        Math.abs(latitude - region.latitude) <= region.latitudeDelta / 2 &&
        Math.abs(longitude - region.longitude) <= region.longitudeDelta / 2
    );
}

export interface MapBounds {
    minLatitude: number;
    maxLatitude: number;
    minLongitude: number;
    maxLongitude: number;
}

const MIN_SPAN = 0.0001;

/**
 * Converts a map region (centre + deltas) into the bounding box `GET /api/map` expects.
 * Values are clamped to valid WGS84 ranges. The backend rejects min >= max and antimeridian boxes,
 * so a padded or world-scale viewport is clipped rather than wrapped.
 */
export function regionToMapBounds(region: Region, pad = 1): MapBounds | null {
    const latDelta = Math.max(region.latitudeDelta * pad, MIN_SPAN);
    const lonDelta = Math.max(region.longitudeDelta * pad, MIN_SPAN);

    const minLatitude = Math.max(-90, region.latitude - latDelta / 2);
    const maxLatitude = Math.min(90, region.latitude + latDelta / 2);
    const minLongitude = Math.max(-180, region.longitude - lonDelta / 2);
    const maxLongitude = Math.min(180, region.longitude + lonDelta / 2);

    if (!(minLatitude < maxLatitude) || !(minLongitude < maxLongitude)) {
        return null;
    }

    return { minLatitude, maxLatitude, minLongitude, maxLongitude };
}
