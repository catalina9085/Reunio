import { useCallback, useEffect, useRef, useState } from "react";

import { useIsDemoSession } from "../context/AuthContext";
import i18n from "../i18n";
import { organizationsService } from "../services/organizations.service";
import type { NearbyOrganizationsQuery, OrganizationSummary } from "../types/organizations";
import { errorMessage, isAbortError, uniqueById } from "../utils/cursor";

export type NearbyOrganizationsStatus = "loading" | "ready" | "error";

/**
 * Nearby NGOs and clinics around a point. Demo callers should keep using mock / analyze data.
 * A real session uses GET /api/organizations/nearby.
 */
export function useNearbyOrganizations(
    query: NearbyOrganizationsQuery | null,
    enabled: boolean
) {
    const isDemo = useIsDemoSession();
    const active = enabled && !isDemo && query !== null;
    const [organizations, setOrganizations] = useState<OrganizationSummary[]>([]);
    const [status, setStatus] = useState<NearbyOrganizationsStatus>(
        active ? "loading" : "ready"
    );
    const [error, setError] = useState<string | null>(null);
    const requestId = useRef(0);
    const abortRef = useRef<AbortController | null>(null);

    const queryKey = query ? JSON.stringify(query) : "";

    const load = useCallback(async () => {
        if (!active || !query) {
            setOrganizations([]);
            setStatus("ready");
            setError(null);
            return;
        }

        const current = ++requestId.current;
        abortRef.current?.abort();
        const controller = new AbortController();
        abortRef.current = controller;

        setError(null);
        setStatus("loading");

        try {
            const items = await organizationsService.nearby(query, controller.signal);
            if (current !== requestId.current) return;
            setOrganizations(uniqueById(items));
            setStatus("ready");
        } catch (caught) {
            if (current !== requestId.current || isAbortError(caught)) return;
            setError(errorMessage(caught, i18n.t("errors.generic")));
            setStatus("error");
            setOrganizations([]);
        }
        // query is represented by queryKey
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [active, queryKey]);

    useEffect(() => {
        if (!active) {
            requestId.current += 1;
            abortRef.current?.abort();
            return;
        }

        // Starts a nearby fetch for the current point.
        // eslint-disable-next-line react-hooks/set-state-in-effect
        void load();

        return () => {
            abortRef.current?.abort();
        };
    }, [active, load]);

    return {
        organizations: active ? organizations : [],
        status: active ? status : ("ready" as NearbyOrganizationsStatus),
        error: active ? error : null,
        retry: () => void load(),
    };
}
