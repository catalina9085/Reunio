import {
    createContext,
    useCallback,
    useContext,
    useMemo,
    useRef,
    useState,
    type ReactNode,
} from "react";

import type { AnimalSpecies, PostStatus } from "../types/enums";
import type { PostDetails, PostImage } from "../types/posts";
import { useAuth, useIsDemoSession } from "./AuthContext";

/** Confirmed server fields that lists and details overlay until the next fetch. */
export interface PostPatch {
    isSaved?: boolean;
    status?: PostStatus;
    resolvedAt?: string | null;
    commentCount?: number;
    species?: AnimalSpecies;
    animalName?: string | null;
    breed?: string | null;
    shortDescription?: string;
    locationDescription?: string | null;
    latitude?: number;
    longitude?: number;
    isLocationApproximate?: boolean;
    incidentAt?: string;
    identifyingDetails?: string | null;
    description?: string | null;
    updatedAt?: string;
    mainImageUrl?: string | null;
    images?: PostImage[];
}

interface PostSyncContextValue {
    applyPatch: <T extends { id: string }>(post: T) => T;
    rememberPatch: (id: string, patch: PostPatch) => void;
    beginAction: (key: string) => boolean;
    endAction: (key: string) => void;
    /** Bumped after a confirmed write that changes list or map membership. */
    listsEpoch: number;
    invalidateLists: () => void;
}

/** Overlay fields from a confirmed `PostDetailsDto` onto lists, map and details. */
export function patchFromDetails(details: PostDetails): PostPatch {
    return {
        isSaved: details.isSaved,
        status: details.status,
        resolvedAt: details.resolvedAt,
        commentCount: details.commentCount,
        species: details.species,
        animalName: details.animalName,
        breed: details.breed,
        shortDescription: details.shortDescription,
        locationDescription: details.locationDescription,
        latitude: details.latitude,
        longitude: details.longitude,
        isLocationApproximate: details.isLocationApproximate,
        incidentAt: details.incidentAt,
        identifyingDetails: details.identifyingDetails,
        description: details.description,
        updatedAt: details.updatedAt,
        mainImageUrl: details.mainImageUrl,
        images: details.images,
    };
}

const PostSyncContext = createContext<PostSyncContextValue | null>(null);

function mergePatch(current: PostPatch | undefined, next: PostPatch): PostPatch {
    return { ...current, ...next };
}

export function PostSyncProvider({ children }: { children: ReactNode }) {
    const { user } = useAuth();
    const isDemo = useIsDemoSession();
    const sessionKey = `${user?.id ?? ""}:${isDemo ? "demo" : "api"}`;

    const [stored, setStored] = useState<{
        sessionKey: string;
        patches: Record<string, PostPatch>;
    }>({ sessionKey, patches: {} });
    const [lists, setLists] = useState({ sessionKey, epoch: 0 });
    const inFlight = useRef({ sessionKey, keys: new Set<string>() });

    const patches = useMemo(
        () => (stored.sessionKey === sessionKey ? stored.patches : {}),
        [stored, sessionKey]
    );
    const listsEpoch = lists.sessionKey === sessionKey ? lists.epoch : 0;

    const rememberPatch = useCallback(
        (id: string, patch: PostPatch) => {
            setStored((current) => {
                const base = current.sessionKey === sessionKey ? current.patches : {};
                return {
                    sessionKey,
                    patches: {
                        ...base,
                        [id]: mergePatch(base[id], patch),
                    },
                };
            });
        },
        [sessionKey]
    );

    const applyPatch = useCallback(
        <T extends { id: string }>(post: T): T => {
            const patch = patches[post.id];
            return patch ? { ...post, ...patch } : post;
        },
        [patches]
    );

    const beginAction = useCallback(
        (key: string) => {
            if (inFlight.current.sessionKey !== sessionKey) {
                inFlight.current = { sessionKey, keys: new Set() };
            }
            if (inFlight.current.keys.has(key)) return false;
            inFlight.current.keys.add(key);
            return true;
        },
        [sessionKey]
    );

    const endAction = useCallback((key: string) => {
        inFlight.current.keys.delete(key);
    }, []);

    const invalidateLists = useCallback(() => {
        setLists((current) => ({
            sessionKey,
            epoch: (current.sessionKey === sessionKey ? current.epoch : 0) + 1,
        }));
    }, [sessionKey]);

    const value = useMemo(
        () => ({
            applyPatch,
            rememberPatch,
            beginAction,
            endAction,
            listsEpoch,
            invalidateLists,
        }),
        [applyPatch, rememberPatch, beginAction, endAction, listsEpoch, invalidateLists]
    );

    return <PostSyncContext.Provider value={value}>{children}</PostSyncContext.Provider>;
}

export function usePostSync(): PostSyncContextValue {
    const context = useContext(PostSyncContext);
    if (!context) throw new Error("usePostSync must be used inside PostSyncProvider");
    return context;
}
