import { useCallback, useEffect, useRef, useState } from "react";

import i18n from "../i18n";
import type { CursorPage } from "../types/common";
import { appendUniqueById, errorMessage } from "../utils/cursor";

export type LoadStatus = "loading" | "ready" | "error";

type FetchPage<T> = (cursor: string | null) => Promise<CursorPage<T>>;

/**
 * Cursor-paged list (`cursor` / `limit`, `{ items, nextCursor }`).
 * `resetKey` must change whenever the query identity changes so pagination restarts
 * and a late response cannot overwrite a newer one.
 */
export function useCursorList<T extends { id: string }>(
    enabled: boolean,
    resetKey: string,
    fetchPage: FetchPage<T>
) {
    const [items, setItems] = useState<T[]>([]);
    const [nextCursor, setNextCursor] = useState<string | null>(null);
    const [status, setStatus] = useState<LoadStatus>(enabled ? "loading" : "ready");
    const [isLoadingMore, setIsLoadingMore] = useState(false);
    const [isRefreshing, setIsRefreshing] = useState(false);
    const [error, setError] = useState<string | null>(null);
    const [loadMoreFailed, setLoadMoreFailed] = useState(false);

    const requestId = useRef(0);
    const fetchPageRef = useRef(fetchPage);

    useEffect(() => {
        fetchPageRef.current = fetchPage;
    }, [fetchPage]);

    const loadFirst = useCallback(
        async (mode: "replace" | "refresh") => {
            if (!enabled) return;

            const id = ++requestId.current;
            setError(null);
            setLoadMoreFailed(false);
            setIsLoadingMore(false);

            if (mode === "refresh") setIsRefreshing(true);
            else {
                setStatus("loading");
                setItems([]);
                setNextCursor(null);
            }

            try {
                const page = await fetchPageRef.current(null);
                if (id !== requestId.current) return;

                setItems(page.items);
                setNextCursor(page.nextCursor);
                setStatus("ready");
            } catch (caught) {
                if (id !== requestId.current) return;

                setError(errorMessage(caught, i18n.t("errors.generic")));
                setStatus("error");
                if (mode !== "refresh") {
                    setItems([]);
                    setNextCursor(null);
                }
            } finally {
                if (id === requestId.current) setIsRefreshing(false);
            }
        },
        [enabled]
    );

    useEffect(() => {
        if (!enabled) {
            requestId.current += 1;
            return;
        }

        // Starts a fetch for the current query; loading state is set before the request.
        // eslint-disable-next-line react-hooks/set-state-in-effect
        void loadFirst("replace");
    }, [enabled, resetKey, loadFirst]);

    const loadMore = useCallback(async () => {
        if (
            !enabled ||
            status !== "ready" ||
            isLoadingMore ||
            isRefreshing ||
            !nextCursor
        ) {
            return;
        }

        const id = requestId.current;
        const cursor = nextCursor;
        setIsLoadingMore(true);

        try {
            const page = await fetchPageRef.current(cursor);
            if (id !== requestId.current) return;

            setItems((current) => appendUniqueById(current, page.items));
            setNextCursor(page.nextCursor);
            setLoadMoreFailed(false);
        } catch {
            // Keep the pages already on screen. Auto-fill must not retry in a loop.
            if (id === requestId.current) setLoadMoreFailed(true);
        } finally {
            if (id === requestId.current) setIsLoadingMore(false);
        }
    }, [enabled, status, isLoadingMore, isRefreshing, nextCursor]);

    const refresh = useCallback(() => loadFirst("refresh"), [loadFirst]);
    const retry = useCallback(() => loadFirst("replace"), [loadFirst]);

    if (!enabled) {
        return {
            items: [] as T[],
            status: "ready" as const,
            error: null as string | null,
            hasMore: false,
            isLoadingMore: false,
            isRefreshing: false,
            loadMoreFailed: false,
            loadMore,
            refresh,
            retry,
        };
    }

    return {
        items,
        status,
        error,
        hasMore: nextCursor !== null,
        isLoadingMore,
        isRefreshing,
        loadMoreFailed,
        loadMore,
        refresh,
        retry,
    };
}
