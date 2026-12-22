import { useCallback, useMemo } from "react";

import { useCurrentUser, useIsDemoSession } from "../context/AuthContext";
import { usePostSync } from "../context/PostSyncContext";
import { useReports } from "../context/ReportsContext";
import { postsService } from "../services/posts.service";
import type { PostSummary } from "../types/posts";
import type { AppPostDetails } from "../types/ui";
import { useCursorList } from "./useCursorList";
import { useRefreshOnListInvalidation } from "./useListInvalidation";

const API_PAGE_SIZE = 20;

function useDemoSavedPosts(enabled: boolean) {
    const { posts } = useReports();
    const items = useMemo(
        () => (enabled ? posts.filter((post) => post.isSaved) : []),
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

function useApiSavedPosts(enabled: boolean, profileId: string) {
    const { applyPatch } = usePostSync();
    const fetchPage = useCallback(
        (cursor: string | null) =>
            postsService.saved({
                cursor: cursor ?? undefined,
                limit: API_PAGE_SIZE,
            }),
        []
    );

    const list = useCursorList<PostSummary>(enabled, profileId, fetchPage);
    useRefreshOnListInvalidation(list.refresh, enabled);
    const items = useMemo(
        () =>
            list.items
                .map((post) => applyPatch(post))
                .filter((post) => post.isSaved),
        [list.items, applyPatch]
    );

    return {
        ...list,
        items,
        total: items.length,
    };
}

/** Saved posts for the signed-in user. Demo mode reads the mock store. */
export function useSavedPosts() {
    const user = useCurrentUser();
    const isDemo = useIsDemoSession();
    const demo = useDemoSavedPosts(isDemo);
    const api = useApiSavedPosts(!isDemo && user.id.length > 0, user.id);
    return isDemo ? demo : api;
}
