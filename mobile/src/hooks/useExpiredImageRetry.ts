import { useCallback, useRef } from "react";

/**
 * Reloads once after an image read URL fails, matching the details-screen retry.
 * A later failure in the same mount does not start another request.
 */
export function useExpiredImageRetry(reload: () => void, enabled: boolean) {
    const tried = useRef(false);

    return useCallback(() => {
        if (!enabled || tried.current) return;
        tried.current = true;
        reload();
    }, [enabled, reload]);
}
