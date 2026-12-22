import { useCallback, useEffect, useMemo, useRef, useState } from "react";

import { useIsDemoSession } from "../context/AuthContext";
import { usePostSync } from "../context/PostSyncContext";
import { useReports } from "../context/ReportsContext";
import { postsService } from "../services/posts.service";
import type { PostFeedQuery, PostSummary } from "../types/posts";
import type { AppPostSummary } from "../types/ui";
import { filterPosts, type FeedFilters } from "../utils/filters";
import { useCursorList, type LoadStatus } from "./useCursorList";
import { useRefreshOnListInvalidation } from "./useListInvalidation";

const DEMO_PAGE_SIZE = 6;
const API_PAGE_SIZE = 20;
const QUERY_MAX = 100;

export type FeedStatus = LoadStatus;

const wait = (ms: number) => new Promise((resolve) => setTimeout(resolve, ms));

function clipQuery(value: string): string | undefined {
    const trimmed = value.trim();
    if (!trimmed) return undefined;
    return trimmed.slice(0, QUERY_MAX);
}

function toFeedQuery(filters: FeedFilters, cursor: string | null): PostFeedQuery {
    return {
        search: clipQuery(filters.search),
        type: filters.type === "All" ? undefined : filters.type,
        species: filters.species ?? undefined,
        period: filters.period ?? undefined,
        location: clipQuery(filters.location),
        cursor: cursor ?? undefined,
        limit: API_PAGE_SIZE,
    };
}

function useDemoFeed(filters: FeedFilters, enabled: boolean) {
    const { posts } = useReports();

    const [status, setStatus] = useState<FeedStatus>(enabled ? "loading" : "ready");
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
        if (!enabled) return;

        const id = ++requestId.current;
        setStatus("loading");
        setPage(1);

        try {
            await fetchPage(1);
            if (id === requestId.current) setStatus("ready");
        } catch {
            if (id === requestId.current) setStatus("error");
        }
    }, [enabled, fetchPage]);

    useEffect(() => {
        if (!enabled) {
            requestId.current += 1;
            return;
        }

        // Simulated demo request; the API path uses useCursorList.
        // eslint-disable-next-line react-hooks/set-state-in-effect
        load();
    }, [enabled, load, filtersKey]);

    const active = useMemo(
        () =>
            filterPosts(
                posts.filter((post) => post.status === "Active"),
                filters
            ),
        // eslint-disable-next-line react-hooks/exhaustive-deps
        [posts, filtersKey]
    );

    const items: AppPostSummary[] = enabled ? active.slice(0, page * DEMO_PAGE_SIZE) : [];
    const hasMore = items.length < active.length;

    const loadMore = useCallback(async () => {
        if (!enabled || status !== "ready" || isLoadingMore || !hasMore) return;

        setIsLoadingMore(true);
        try {
            const next = await fetchPage(page + 1);
            setPage(next);
        } finally {
            setIsLoadingMore(false);
        }
    }, [enabled, status, isLoadingMore, hasMore, fetchPage, page]);

    const refresh = useCallback(async () => {
        if (!enabled) return;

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
    }, [enabled, fetchPage]);

    return {
        items,
        total: enabled ? active.length : 0,
        status: enabled ? status : "ready",
        error: null as string | null,
        hasMore: enabled ? hasMore : false,
        isLoadingMore: enabled ? isLoadingMore : false,
        isRefreshing: enabled ? isRefreshing : false,
        loadMore,
        refresh,
        retry: load,
    };
}

function useApiFeed(filters: FeedFilters, enabled: boolean) {
    const filtersKey = JSON.stringify(filters);
    const { applyPatch } = usePostSync();

    const fetchPage = useCallback(
        (cursor: string | null) => postsService.feed(toFeedQuery(filters, cursor)),
        // filters is represented by filtersKey
        // eslint-disable-next-line react-hooks/exhaustive-deps
        [filtersKey]
    );

    const list = useCursorList<PostSummary>(enabled, filtersKey, fetchPage);
    useRefreshOnListInvalidation(list.refresh, enabled);
    const items = useMemo(
        () =>
            list.items
                .map((post) => applyPatch(post))
                .filter((post) => post.status === "Active"),
        [list.items, applyPatch]
    );

    return {
        ...list,
        items,
        total: items.length,
    };
}

/**
 * Paginated, filterable feed of active reports (newest first).
 * Demo mode keeps the local mock list. A real session uses GET /api/posts.
 */
export function useFeed(filters: FeedFilters) {
    const isDemo = useIsDemoSession();
    const demo = useDemoFeed(filters, isDemo);
    const api = useApiFeed(filters, !isDemo);
    return isDemo ? demo : api;
}
