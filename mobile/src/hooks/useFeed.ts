import { useCallback, useEffect, useMemo, useRef, useState } from "react";

import { useReports } from "../context/ReportsContext";
import type { AppPostSummary } from "../types/ui";
import { filterPosts, type FeedFilters } from "../utils/filters";

const PAGE_SIZE = 6;

export type FeedStatus = "loading" | "ready" | "error";

const wait = (ms: number) => new Promise((resolve) => setTimeout(resolve, ms));

/**
 * Paginated, filterable feed of active reports (newest first).
 *
 * Pagination is simulated on top of the local mock data. When the app is
 * linked to GET /api/posts, only `fetchPage` needs to change.
 */
export function useFeed(filters: FeedFilters) {
    const { posts } = useReports();

    const [status, setStatus] = useState<FeedStatus>("loading");
    const [page, setPage] = useState(1);
    const [isLoadingMore, setIsLoadingMore] = useState(false);
    const [isRefreshing, setIsRefreshing] = useState(false);
    const requestId = useRef(0);

    const filtersKey = JSON.stringify(filters);

    const fetchPage = useCallback(async (nextPage: number) => {
        await wait(nextPage === 1 ? 450 : 600);
        return nextPage;
    }, []);

    const load = useCallback(async () => {
        const id = ++requestId.current;
        setStatus("loading");
        setPage(1);

        try {
            await fetchPage(1);
            if (id === requestId.current) setStatus("ready");
        } catch {
            if (id === requestId.current) setStatus("error");
        }
    }, [fetchPage]);

    // Reset pagination whenever the search query or filters change.
    useEffect(() => {
        // load() resets the simulated request state; replaced by a real request later.
        // eslint-disable-next-line react-hooks/set-state-in-effect
        load();
    }, [load, filtersKey]);

    const active = useMemo(
        () =>
            filterPosts(
                posts.filter((post) => post.status === "Active"),
                filters
            ),
        // eslint-disable-next-line react-hooks/exhaustive-deps
        [posts, filtersKey]
    );

    const items: AppPostSummary[] = active.slice(0, page * PAGE_SIZE);
    const hasMore = items.length < active.length;

    const loadMore = useCallback(async () => {
        if (status !== "ready" || isLoadingMore || !hasMore) return;

        setIsLoadingMore(true);
        try {
            const next = await fetchPage(page + 1);
            setPage(next);
        } finally {
            setIsLoadingMore(false);
        }
    }, [status, isLoadingMore, hasMore, fetchPage, page]);

    const refresh = useCallback(async () => {
        setIsRefreshing(true);
        try {
            await fetchPage(1);
            setPage(1);
            setStatus("ready");
        } catch {
            setStatus("error");
        } finally {
            setIsRefreshing(false);
        }
    }, [fetchPage]);

    return {
        items,
        total: active.length,
        status,
        hasMore,
        isLoadingMore,
        isRefreshing,
        loadMore,
        refresh,
        retry: load,
    };
}
