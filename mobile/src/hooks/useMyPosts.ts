import { useCallback, useEffect, useMemo } from "react";

import { useCurrentUser, useIsDemoSession } from "../context/AuthContext";
import { usePostSync } from "../context/PostSyncContext";
import { useReports } from "../context/ReportsContext";
import { postsService } from "../services/posts.service";
import type { PostSummary } from "../types/posts";
import type { AppPostDetails } from "../types/ui";
import { useCursorList } from "./useCursorList";
import { useRefreshOnListInvalidation } from "./useListInvalidation";

const API_PAGE_SIZE = 20;

function useDemoMyPosts(enabled: boolean) {
    const { posts } = useReports();
    const items = useMemo(
        () => (enabled ? posts.filter((post) => post.isOwner) : []),
        [enabled, posts]
    );

    return {
        items: items as (AppPostDetails | PostSummary)[],
        status: "ready" as const,
        error: null as string | null,
        hasMore: false,
        isLoadingMore: false,
        isRefreshing: false,
        loadMoreFailed: false,
        loadMore: async () => undefined,
        refresh: async () => undefined,
        retry: async () => undefined,
        total: items.length,
    };
}

function useApiMyPosts(enabled: boolean, profileId: string) {
    const { applyPatch } = usePostSync();
    const fetchPage = useCallback(
        (cursor: string | null) =>
            postsService.mine({
                cursor: cursor ?? undefined,
                limit: API_PAGE_SIZE,
            }),
        []
    );

    // GET /api/posts/mine uses the token identity. The local profile id is the
    // session key so a previous account's page cannot land on a new sign-in.
    const list = useCursorList<PostSummary>(enabled, profileId, fetchPage);
    useRefreshOnListInvalidation(list.refresh, enabled);
    const items = useMemo(
        () => list.items.map((post) => applyPatch(post)),
        [list.items, applyPatch]
    );

    return {
        ...list,
        items,
        total: items.length,
    };
}

/** Authenticated user's posts, including resolved. Demo mode reads the mock store. */
export function useMyPosts() {
    const user = useCurrentUser();
    const isDemo = useIsDemoSession();
    const demo = useDemoMyPosts(isDemo);
    const api = useApiMyPosts(!isDemo && user.id.length > 0, user.id);
    return isDemo ? demo : api;
}

/** Loads the next page when a client-side status tab has no matches yet. */
export function useFillFilteredPages(
    visibleCount: number,
    hasMore: boolean,
    status: string,
    isLoadingMore: boolean,
    loadMoreFailed: boolean,
    loadMore: () => Promise<void>
) {
    useEffect(() => {
        if (
            status !== "ready" ||
            visibleCount > 0 ||
            !hasMore ||
            isLoadingMore ||
            loadMoreFailed
        ) {
            return;
        }
        void loadMore();
    }, [visibleCount, hasMore, status, isLoadingMore, loadMoreFailed, loadMore]);
}
