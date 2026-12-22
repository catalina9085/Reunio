import { useCallback, useEffect, useMemo, useRef, useState } from "react";

import { useIsDemoSession } from "../context/AuthContext";
import { usePostSync } from "../context/PostSyncContext";
import { useReports } from "../context/ReportsContext";
import { organizations as mockOrganizations } from "../data/mock";
import i18n from "../i18n";
import { mapService } from "../services/map.service";
import type { OrganizationSummary } from "../types/organizations";
import type { PostSummary } from "../types/posts";
import type { AppPostSummary } from "../types/ui";
import { errorMessage, isAbortError, uniqueById } from "../utils/cursor";
import {
    EMPTY_ADVANCED_FILTERS,
    filterPosts,
    type AdvancedFilters,
} from "../utils/filters";
import { regionToMapBounds, type Region } from "../utils/geo";
import { useDebounced } from "./useDebounced";
import { useRefreshOnListInvalidation } from "./useListInvalidation";

export type MapCategories = {
    lost: boolean;
    found: boolean;
    ngo: boolean;
    clinic: boolean;
};

export type MapMarkersStatus = "loading" | "ready" | "error";

export type MapPost = AppPostSummary | PostSummary;

const REGION_DEBOUNCE_MS = 400;
/** Matches the extra margin the map already uses when clustering the visible area. */
const VIEWPORT_PAD = 1.15;

function hasFiniteCoordinates(
    latitude: number | null | undefined,
    longitude: number | null | undefined
): latitude is number {
    return (
        typeof latitude === "number" &&
        typeof longitude === "number" &&
        Number.isFinite(latitude) &&
        Number.isFinite(longitude)
    );
}

function useDemoMapMarkers(
    categories: MapCategories,
    advanced: AdvancedFilters,
    enabled: boolean
) {
    const { posts } = useReports();

    const visiblePosts = useMemo(() => {
        if (!enabled) return [] as AppPostSummary[];

        return filterPosts(
            posts.filter(
                (post) =>
                    post.status === "Active" &&
                    hasFiniteCoordinates(post.latitude, post.longitude) &&
                    ((post.type === "Lost" && categories.lost) ||
                        (post.type === "Found" && categories.found))
            ),
            { search: "", type: "All", ...advanced, location: "" }
        );
    }, [enabled, posts, categories, advanced]);

    const visibleOrganizations = useMemo(() => {
        if (!enabled) return [] as OrganizationSummary[];

        return mockOrganizations.filter(
            (organization) =>
                (organization.type === "NGO" && categories.ngo) ||
                (organization.type === "VeterinaryClinic" && categories.clinic)
        );
    }, [enabled, categories]);

    return {
        posts: visiblePosts as MapPost[],
        organizations: visibleOrganizations,
        status: "ready" as MapMarkersStatus,
        error: null as string | null,
        retry: () => undefined,
    };
}

function useApiMapMarkers(
    region: Region,
    categories: MapCategories,
    advanced: AdvancedFilters,
    enabled: boolean
) {
    const { applyPatch } = usePostSync();
    const debouncedRegion = useDebounced(region, REGION_DEBOUNCE_MS);
    const [posts, setPosts] = useState<PostSummary[]>([]);
    const [organizations, setOrganizations] = useState<OrganizationSummary[]>([]);
    const [status, setStatus] = useState<MapMarkersStatus>(enabled ? "loading" : "ready");
    const [error, setError] = useState<string | null>(null);
    const requestId = useRef(0);
    const abortRef = useRef<AbortController | null>(null);
    const hasLoaded = useRef(false);

    const queryKey = JSON.stringify({
        bounds: regionToMapBounds(debouncedRegion, VIEWPORT_PAD),
        includeLost: categories.lost,
        includeFound: categories.found,
        includeNgos: categories.ngo,
        includeClinics: categories.clinic,
        species: advanced.species,
        period: advanced.period,
    });

    const load = useCallback(async () => {
        if (!enabled) return;

        const bounds = regionToMapBounds(debouncedRegion, VIEWPORT_PAD);
        const id = ++requestId.current;
        abortRef.current?.abort();
        const controller = new AbortController();
        abortRef.current = controller;

        if (!bounds) {
            setPosts([]);
            setOrganizations([]);
            setError(null);
            setStatus("ready");
            hasLoaded.current = true;
            return;
        }

        const noneSelected =
            !categories.lost &&
            !categories.found &&
            !categories.ngo &&
            !categories.clinic;

        if (noneSelected) {
            setPosts([]);
            setOrganizations([]);
            setError(null);
            setStatus("ready");
            hasLoaded.current = true;
            return;
        }

        setError(null);
        if (!hasLoaded.current) setStatus("loading");

        try {
            const response = await mapService.get(
                {
                    ...bounds,
                    includeLost: categories.lost,
                    includeFound: categories.found,
                    includeNgos: categories.ngo,
                    includeClinics: categories.clinic,
                    species: advanced.species ?? undefined,
                    period: advanced.period ?? undefined,
                },
                controller.signal
            );

            if (id !== requestId.current) return;

            setPosts(
                uniqueById(response.posts).filter((post) =>
                    hasFiniteCoordinates(post.latitude, post.longitude)
                )
            );
            setOrganizations(
                uniqueById(response.organizations).filter((organization) =>
                    hasFiniteCoordinates(organization.latitude, organization.longitude)
                )
            );
            setStatus("ready");
            hasLoaded.current = true;
        } catch (caught) {
            if (id !== requestId.current || isAbortError(caught)) return;

            setError(errorMessage(caught, i18n.t("map.loadFailed")));
            setStatus("error");
            if (!hasLoaded.current) {
                setPosts([]);
                setOrganizations([]);
            }
        }
        // queryKey captures region, categories and filters.
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [enabled, queryKey]);

    useEffect(() => {
        if (!enabled) {
            requestId.current += 1;
            abortRef.current?.abort();
            hasLoaded.current = false;
            return;
        }

        // Starts a fetch for the current viewport and filters.
        // eslint-disable-next-line react-hooks/set-state-in-effect
        void load();

        return () => {
            abortRef.current?.abort();
        };
    }, [enabled, load]);

    useRefreshOnListInvalidation(load, enabled);

    const patchedPosts = useMemo(
        () => posts.map((post) => applyPatch(post)),
        [posts, applyPatch]
    );

    if (!enabled) {
        return {
            posts: [] as MapPost[],
            organizations: [] as OrganizationSummary[],
            status: "ready" as MapMarkersStatus,
            error: null as string | null,
            retry: () => undefined,
        };
    }

    return {
        posts: patchedPosts as MapPost[],
        organizations,
        status,
        error,
        retry: () => void load(),
    };
}

/**
 * Map markers for the current session.
 * Demo mode keeps the in-memory mock posts and organizations.
 * A real session loads GET /api/map for the visible bounding box.
 */
export function useMapMarkers(
    region: Region,
    categories: MapCategories,
    advanced: AdvancedFilters = EMPTY_ADVANCED_FILTERS
) {
    const isDemo = useIsDemoSession();
    const demo = useDemoMapMarkers(categories, advanced, isDemo);
    const api = useApiMapMarkers(region, categories, advanced, !isDemo);
    return isDemo ? demo : api;
}
