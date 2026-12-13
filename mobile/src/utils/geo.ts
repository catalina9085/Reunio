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
