import {
    createContext,
    useCallback,
    useContext,
    useMemo,
    useRef,
    useState,
    type ReactNode,
} from "react";

import type { PostStatus } from "../types/enums";
import { useAuth, useIsDemoSession } from "./AuthContext";

/** Confirmed server fields that lists and details overlay until the next fetch. */
export interface PostPatch {
    isSaved?: boolean;
    status?: PostStatus;
    resolvedAt?: string | null;
    commentCount?: number;
}

interface PostSyncContextValue {
    applyPatch: <T extends { id: string }>(post: T) => T;
    rememberPatch: (id: string, patch: PostPatch) => void;
    beginAction: (key: string) => boolean;
    endAction: (key: string) => void;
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
    const inFlight = useRef({ sessionKey, keys: new Set<string>() });

    const patches = useMemo(
        () => (stored.sessionKey === sessionKey ? stored.patches : {}),
        [stored, sessionKey]
    );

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

    const value = useMemo(
        () => ({
            applyPatch,
            rememberPatch,
            beginAction,
            endAction,
        }),
        [applyPatch, rememberPatch, beginAction, endAction]
    );

    return <PostSyncContext.Provider value={value}>{children}</PostSyncContext.Provider>;
}

export function usePostSync(): PostSyncContextValue {
    const context = useContext(PostSyncContext);
    if (!context) throw new Error("usePostSync must be used inside PostSyncProvider");
    return context;
}
