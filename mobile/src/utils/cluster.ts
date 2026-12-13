import type { Region } from "./geo";

export interface ClusterInput<T> {
    id: string;
    latitude: number;
    longitude: number;
    data: T;
}

export type ClusterOutput<T> =
    | { kind: "single"; item: ClusterInput<T> }
    | {
          kind: "cluster";
          id: string;
          latitude: number;
          longitude: number;
          items: ClusterInput<T>[];
      };

/**
 * Very small grid-based clustering. Good enough for a few hundred markers
 * returned for the visible area; the backend should cap the result size.
 */
export function clusterItems<T>(
    items: ClusterInput<T>[],
    region: Region,
    cellsAcross = 7
): ClusterOutput<T>[] {
    // Zoomed in far enough: show every marker.
    if (region.latitudeDelta < 0.06) {
        return items.map((item) => ({ kind: "single", item }));
    }

    const cellLat = region.latitudeDelta / cellsAcross;
    const cellLng = region.longitudeDelta / cellsAcross;
    const cells = new Map<string, ClusterInput<T>[]>();

    for (const item of items) {
        const key = `${Math.floor(item.latitude / cellLat)}:${Math.floor(
            item.longitude / cellLng
        )}`;
        const bucket = cells.get(key);
        if (bucket) bucket.push(item);
        else cells.set(key, [item]);
    }

    const output: ClusterOutput<T>[] = [];

    for (const [key, bucket] of cells) {
        if (bucket.length === 1) {
            output.push({ kind: "single", item: bucket[0] });
            continue;
        }

        output.push({
            kind: "cluster",
            id: `cluster-${key}-${bucket.length}`,
            latitude:
                bucket.reduce((sum, item) => sum + item.latitude, 0) /
                bucket.length,
            longitude:
                bucket.reduce((sum, item) => sum + item.longitude, 0) /
                bucket.length,
            items: bucket,
        });
    }

    return output;
}
