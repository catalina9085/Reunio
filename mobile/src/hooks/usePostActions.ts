import { useCallback } from "react";

import { useIsDemoSession } from "../context/AuthContext";
import { usePostSync } from "../context/PostSyncContext";
import { useReports } from "../context/ReportsContext";
import { useToast } from "../context/ToastContext";
import i18n from "../i18n";
import { postsService } from "../services/posts.service";
import type { ReportPostRequest } from "../types/posts";
import { errorMessage } from "../utils/cursor";

function saveKey(id: string) {
    return `save:${id}`;
}

function resolveKey(id: string) {
    return `resolve:${id}`;
}

function reportKey(id: string) {
    return `report:${id}`;
}

/**
 * Save, resolve and report. Demo sessions keep the mock store.
 * A real session calls the API and updates shared patches only after success.
 */
export function usePostActions() {
    const isDemo = useIsDemoSession();
    const reports = useReports();
    const sync = usePostSync();
    const { showToast } = useToast();

    const toggleSaved = useCallback(
        async (id: string, currentlySaved: boolean) => {
            if (isDemo) {
                reports.toggleSaved(id);
                return;
            }

            if (!sync.beginAction(saveKey(id))) return;

            try {
                if (currentlySaved) await postsService.unsave(id);
                else await postsService.save(id);
                sync.rememberPatch(id, { isSaved: !currentlySaved });
            } catch (caught) {
                showToast(errorMessage(caught, i18n.t("errors.saveFailed")), "error");
            } finally {
                sync.endAction(saveKey(id));
            }
        },
        [isDemo, reports, sync, showToast]
    );

    const resolvePost = useCallback(
        async (id: string) => {
            if (isDemo) {
                reports.resolvePost(id);
                return true;
            }

            if (!sync.beginAction(resolveKey(id))) return false;

            try {
                await postsService.resolve(id);
                sync.rememberPatch(id, { status: "Resolved" });
                return true;
            } finally {
                sync.endAction(resolveKey(id));
            }
        },
        [isDemo, reports, sync]
    );

    const reportPost = useCallback(
        async (id: string, request: ReportPostRequest) => {
            if (isDemo) {
                await reports.reportPost(id, request);
                return true;
            }

            if (!sync.beginAction(reportKey(id))) return false;

            try {
                await postsService.report(id, request);
                return true;
            } finally {
                sync.endAction(reportKey(id));
            }
        },
        [isDemo, reports, sync]
    );

    return { toggleSaved, resolvePost, reportPost };
}
