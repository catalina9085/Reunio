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
    const nextCursorRef = useRef<string | null>(null);
    const loadLock = useRef(false);

    useEffect(() => {
        fetchPageRef.current = fetchPage;
    }, [fetchPage]);

    const setCursor = useCallback((cursor: string | null) => {
        nextCursorRef.current = cursor;
        setNextCursor(cursor);
    }, []);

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
                setCursor(null);
            }

            try {
                const page = await fetchPageRef.current(null);
                if (id !== requestId.current) return;

                setItems(page.items);
                setCursor(page.nextCursor);
                setStatus("ready");
            } catch (caught) {
                if (id !== requestId.current) return;

                setError(errorMessage(caught, i18n.t("errors.generic")));
                setStatus("error");
                if (mode !== "refresh") {
                    setItems([]);
                    setCursor(null);
                }
            } finally {
                if (id === requestId.current) setIsRefreshing(false);
            }
        },
        [enabled, setCursor]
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

        if (loadLock.current) return;

        const id = requestId.current;
        const cursor = nextCursor;
        loadLock.current = true;
        setIsLoadingMore(true);

        try {
            const page = await fetchPageRef.current(cursor);
            if (id !== requestId.current) return;

            setItems((current) => appendUniqueById(current, page.items));
            setCursor(page.nextCursor);
            setLoadMoreFailed(false);
        } catch {
            // Keep the pages already on screen. Auto-fill must not retry in a loop.
            if (id === requestId.current) setLoadMoreFailed(true);
        } finally {
            loadLock.current = false;
            if (id === requestId.current) setIsLoadingMore(false);
        }
    }, [enabled, status, isLoadingMore, isRefreshing, nextCursor, setCursor]);

    const appendItems = useCallback((incoming: T[]) => {
        if (incoming.length === 0) return;
        setItems((current) => appendUniqueById(current, incoming));
    }, []);

    const updateItems = useCallback((updater: (current: T[]) => T[]) => {
        setItems(updater);
    }, []);

    const loadRemaining = useCallback(async () => {
        if (!enabled) return;

        const id = requestId.current;

        while (nextCursorRef.current) {
            if (id !== requestId.current) return;
            if (loadLock.current) {
                await new Promise((resolve) => setTimeout(resolve, 40));
                continue;
            }

            const cursor = nextCursorRef.current;
            loadLock.current = true;
            setIsLoadingMore(true);

            try {
                const page = await fetchPageRef.current(cursor);
                if (id !== requestId.current) return;

                setItems((current) => appendUniqueById(current, page.items));
                setCursor(page.nextCursor === cursor ? null : page.nextCursor);
                setLoadMoreFailed(false);
            } catch (caught) {
                if (id === requestId.current) setLoadMoreFailed(true);
                throw caught;
            } finally {
                loadLock.current = false;
                if (id === requestId.current) setIsLoadingMore(false);
            }
        }
    }, [enabled, setCursor]);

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
            appendItems,
            updateItems,
            loadRemaining,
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
        appendItems,
        updateItems,
        loadRemaining,
    };
}
