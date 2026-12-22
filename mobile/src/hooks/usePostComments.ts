import { useCallback, useRef } from "react";

import { useIsDemoSession } from "../context/AuthContext";
import { useReports } from "../context/ReportsContext";
import i18n from "../i18n";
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
        createComment: async (_text: string) => {
            throw new Error("Demo comments use the mock store.");
        },
        total: items.length,
        paginatesLocally: true,
    };
}

function useApiPostComments(postId: string | undefined, enabled: boolean) {
    const creating = useRef(false);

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

    const createComment = useCallback(
        async (text: string) => {
            if (!postId) throw new Error(i18n.t("errors.commentSendFailed"));
            if (creating.current) throw new Error(i18n.t("errors.commentSendFailed"));

            creating.current = true;
            try {
                const comment = await commentsService.create(postId, { text });

                // Oldest-first pages: finish the cursor walk so the new comment
                // lands after every earlier comment, then append if the last page
                // did not already include it.
                if (list.hasMore) {
                    try {
                        await list.loadRemaining();
                    } catch {
                        // The comment is stored; keep it visible even if later pages fail.
                    }
                }

                list.appendItems([comment]);
                return comment;
            } finally {
                creating.current = false;
            }
        },
        [postId, list]
    );

    return {
        ...list,
        createComment,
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
