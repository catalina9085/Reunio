import { useEffect, useRef } from "react";

import { usePostSync } from "../context/PostSyncContext";

/**
 * Refreshes a mounted list when a confirmed write invalidates post/map data.
 * The current epoch is recorded on mount so the first fetch is not duplicated.
 */
export function useRefreshOnListInvalidation(
    refresh: () => void | Promise<void>,
    enabled: boolean
) {
    const { listsEpoch } = usePostSync();
    const seenEpoch = useRef(listsEpoch);

    useEffect(() => {
        if (!enabled) {
            seenEpoch.current = listsEpoch;
            return;
        }

        if (seenEpoch.current === listsEpoch) return;
        seenEpoch.current = listsEpoch;
        void refresh();
    }, [enabled, listsEpoch, refresh]);
}
