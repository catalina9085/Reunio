import { useCallback, useEffect, useRef, useState } from "react";

import { useIsDemoSession } from "../context/AuthContext";
import { organizations as mockOrganizations } from "../data/mock";
import i18n from "../i18n";
import { ApiError } from "../services/api";
import { organizationsService } from "../services/organizations.service";
import type { OrganizationSummary } from "../types/organizations";
import { errorMessage, isAbortError } from "../utils/cursor";

export type OrganizationDetailsStatus = "loading" | "ready" | "notFound" | "error";

function useDemoOrganizationDetails(id: string | undefined, enabled: boolean) {
    const organization =
        enabled && id
            ? mockOrganizations.find((item) => item.id === id) ?? null
            : null;

    return {
        organization,
        status: (!enabled ? "ready" : organization ? "ready" : "notFound") as OrganizationDetailsStatus,
        error: null as string | null,
        retry: () => undefined,
    };
}

function useApiOrganizationDetails(id: string | undefined, enabled: boolean) {
    const [organization, setOrganization] = useState<OrganizationSummary | null>(null);
    const [status, setStatus] = useState<OrganizationDetailsStatus>(
        enabled ? "loading" : "ready"
    );
    const [error, setError] = useState<string | null>(null);
    const requestId = useRef(0);
    const abortRef = useRef<AbortController | null>(null);

    const load = useCallback(async () => {
        if (!enabled || !id) {
            setOrganization(null);
            setStatus(enabled ? "notFound" : "ready");
            return;
        }

        const current = ++requestId.current;
        abortRef.current?.abort();
        const controller = new AbortController();
        abortRef.current = controller;

        setError(null);
        setStatus("loading");
        setOrganization(null);

        try {
            const details = await organizationsService.details(id, controller.signal);
            if (current !== requestId.current) return;
            setOrganization(details);
            setStatus("ready");
        } catch (caught) {
            if (current !== requestId.current || isAbortError(caught)) return;

            if (caught instanceof ApiError && caught.status === 404) {
                setOrganization(null);
                setStatus("notFound");
                return;
            }

            setError(errorMessage(caught, i18n.t("errors.generic")));
            setStatus("error");
            setOrganization(null);
        }
    }, [enabled, id]);

    useEffect(() => {
        if (!enabled) {
            requestId.current += 1;
            abortRef.current?.abort();
            return;
        }

        // Starts a fetch for the selected organization.
        // eslint-disable-next-line react-hooks/set-state-in-effect
        void load();

        return () => {
            abortRef.current?.abort();
        };
    }, [enabled, load]);

    if (!enabled) {
        return {
            organization: null,
            status: "ready" as const,
            error: null as string | null,
            retry: () => undefined,
        };
    }

    return {
        organization,
        status,
        error,
        retry: () => void load(),
    };
}

/** Organization details. Demo mode reads the mock list; otherwise GET /api/organizations/{id}. */
export function useOrganizationDetails(id: string | undefined) {
    const isDemo = useIsDemoSession();
    const demo = useDemoOrganizationDetails(id, isDemo);
    const api = useApiOrganizationDetails(id, !isDemo);
    return isDemo ? demo : api;
}
