import { useCallback } from "react";

import { useIsDemoSession } from "../context/AuthContext";
import { useReports } from "../context/ReportsContext";
import { commentsService } from "../services/comments.service";
import type { Comment } from "../types/social";
import { useCursorList } from "./useCursorList";

const API_PAGE_SIZE = 5;

function useDemoPostComments(postId: string | undefined, enabled: boolean) {
    const { getComments } = useReports();
    const items = enabled && postId ? getComments(postId) : [];

    return {
        items,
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
        paginatesLocally: true,
    };
}

function useApiPostComments(postId: string | undefined, enabled: boolean) {
    const fetchPage = useCallback(
        (cursor: string | null) => {
            if (!postId) {
                return Promise.resolve({ items: [] as Comment[], nextCursor: null });
            }

            return commentsService.list(postId, {
                cursor: cursor ?? undefined,
                limit: API_PAGE_SIZE,
            });
        },
        [postId]
    );

    const list = useCursorList<Comment>(enabled && !!postId, postId ?? "", fetchPage);

    return {
        ...list,
        total: list.items.length,
        paginatesLocally: false,
    };
}

/** Comments for one report, oldest first. Demo mode reads the mock store. */
export function usePostComments(postId: string | undefined) {
    const isDemo = useIsDemoSession();
    const demo = useDemoPostComments(postId, isDemo);
    const api = useApiPostComments(postId, !isDemo);
    return isDemo ? demo : api;
}
