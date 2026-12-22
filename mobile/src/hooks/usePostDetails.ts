import { useCallback, useEffect, useRef, useState } from "react";

import { useIsDemoSession } from "../context/AuthContext";
import { usePostSync } from "../context/PostSyncContext";
import { useReports } from "../context/ReportsContext";
import i18n from "../i18n";
import { ApiError } from "../services/api";
import { postsService } from "../services/posts.service";
import type { PostDetails } from "../types/posts";
import type { AppPostDetails } from "../types/ui";
import { errorMessage } from "../utils/cursor";

export type DetailsStatus = "loading" | "ready" | "notFound" | "error";

export type ReportDetails = AppPostDetails | (PostDetails & { color?: string | null });

function fromApi(post: PostDetails): ReportDetails {
    return { ...post, color: null };
}

function useDemoPostDetails(id: string | undefined, enabled: boolean) {
    const { getPost } = useReports();
    const post = enabled && id ? getPost(id) : undefined;

    return {
        post: post ?? null,
        status: (!enabled ? "ready" : post ? "ready" : "notFound") as DetailsStatus,
        error: null as string | null,
        retry: () => undefined,
        reload: () => undefined,
    };
}

function useApiPostDetails(id: string | undefined, enabled: boolean) {
    const { applyPatch } = usePostSync();
    const [post, setPost] = useState<ReportDetails | null>(null);
    const [status, setStatus] = useState<DetailsStatus>(enabled ? "loading" : "ready");
    const [error, setError] = useState<string | null>(null);
    const requestId = useRef(0);

    const load = useCallback(
        async (mode: "replace" | "reload") => {
            if (!enabled || !id) {
                setPost(null);
                setStatus(enabled ? "notFound" : "ready");
                return;
            }

            const current = ++requestId.current;
            setError(null);
            if (mode === "replace") {
                setStatus("loading");
                setPost(null);
            }

            try {
                const details = await postsService.details(id);
                if (current !== requestId.current) return;
                setPost(fromApi(details));
                setStatus("ready");
            } catch (caught) {
                if (current !== requestId.current) return;

                if (caught instanceof ApiError && caught.status === 404) {
                    setPost(null);
                    setStatus("notFound");
                    return;
                }

                setError(errorMessage(caught, i18n.t("errors.generic")));
                setStatus("error");
                if (mode === "replace") setPost(null);
            }
        },
        [enabled, id]
    );

    useEffect(() => {
        if (!enabled) {
            requestId.current += 1;
            return;
        }

        // Starts a fetch for the selected post; loading state is set before the request.
        // eslint-disable-next-line react-hooks/set-state-in-effect
        void load("replace");
    }, [enabled, load]);

    if (!enabled) {
        return {
            post: null,
            status: "ready" as const,
            error: null as string | null,
            retry: () => undefined,
            reload: () => undefined,
        };
    }

    return {
        post: post ? applyPatch(post) : null,
        status,
        error,
        retry: () => void load("replace"),
        // Image URLs expire; a reload asks the API for a fresh set.
        reload: () => void load("reload"),
    };
}

/** Selected report details. Demo mode reads the mock store; otherwise GET /api/posts/{id}. */
export function usePostDetails(id: string | undefined) {
    const isDemo = useIsDemoSession();
    const demo = useDemoPostDetails(id, isDemo);
    const api = useApiPostDetails(id, !isDemo);
    return isDemo ? demo : api;
}
