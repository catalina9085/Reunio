import {
    createContext,
    useCallback,
    useContext,
    useEffect,
    useMemo,
    useRef,
    useState,
    type ReactNode,
} from "react";

import { demoUser } from "../data/mock";
import i18n from "../i18n";
import { registerTokenProvider } from "../services/api";
import {
    getValidAccessToken,
    isAzureConfigured,
    restoreAzureSession,
    signInWithAzure,
    signOutOfAzure,
    type AuthMode,
    type AuthUser,
    type EntraIdentity,
} from "../services/auth";
import { usersService } from "../services/users.service";
import type { UserProfile } from "../types/social";
import { isUserProfile } from "../utils/profile";

interface AuthContextValue {
    user: AuthUser | null;
    isLoading: boolean;
    isLoadingProfile: boolean;
    isBusy: boolean;
    error: string | null;
    profileError: string | null;
    isAzureConfigured: boolean;
    signIn: (mode: AuthMode) => Promise<void>;
    signInAsDemo: () => void;
    signOut: () => Promise<void>;
    retryProfileLoad: () => Promise<void>;
    /** Demo-only local patch. Real sessions must apply a confirmed server profile. */
    updateProfile: (
        patch: Partial<Pick<AuthUser, "displayName" | "profileImageUrl">>
    ) => void;
    /** Stores a confirmed `UserProfileDto` on the current real session. */
    applyProfile: (profile: UserProfile) => void;
    /** Reloads `GET /api/users/me` without leaving the signed-in shell. */
    refreshProfile: () => Promise<void>;
    /**
     * Real sessions: `DELETE /api/users/me`, then the same cleanup as sign-out.
     * Demo sessions: local sign-out only. Failures leave the session signed in.
     */
    deleteAccount: () => Promise<void>;
}

const AuthContext = createContext<AuthContextValue | null>(null);

function userFromProfile(identity: EntraIdentity, profile: UserProfile): AuthUser {
    if (!isUserProfile(profile)) {
        throw new Error(i18n.t("errors.profileLoadFailed"));
    }

    return {
        id: profile.id,
        entraId: identity.entraId,
        displayName: profile.displayName,
        email: profile.email,
        profileImageUrl: profile.profileImageUrl,
    };
}

function profileErrorMessage(caught: unknown): string {
    return caught instanceof Error ? caught.message : i18n.t("errors.profileLoadFailed");
}

export function AuthProvider({ children }: { children: ReactNode }) {
    const [user, setUser] = useState<AuthUser | null>(null);
    const [isLoading, setIsLoading] = useState(isAzureConfigured);
    const [isLoadingProfile, setIsLoadingProfile] = useState(false);
    const [isBusy, setIsBusy] = useState(false);
    const [error, setError] = useState<string | null>(null);
    const [profileError, setProfileError] = useState<string | null>(null);

    // Bumped on sign-out and on every new profile load so a late response cannot
    // restore a previous session's profile.
    const sessionEpochRef = useRef(0);
    const entraIdentityRef = useRef<EntraIdentity | null>(null);
    const profileRefreshLock = useRef(false);
    const deleteAccountLock = useRef(false);

    const loadLocalProfile = useCallback(async (identity: EntraIdentity, epoch: number) => {
        if (epoch !== sessionEpochRef.current) return;

        entraIdentityRef.current = identity;
        setIsLoadingProfile(true);

        try {
            const profile = await usersService.getProfile();
            if (epoch !== sessionEpochRef.current) return;

            setUser(userFromProfile(identity, profile));
            setProfileError(null);
            setError(null);
        } finally {
            if (epoch === sessionEpochRef.current) setIsLoadingProfile(false);
        }
    }, []);

    useEffect(() => {
        registerTokenProvider(getValidAccessToken);

        if (!isAzureConfigured) return;

        let cancelled = false;
        const epoch = ++sessionEpochRef.current;

        (async () => {
            try {
                const restored = await restoreAzureSession();
                if (cancelled || epoch !== sessionEpochRef.current) return;

                if (!restored) {
                    entraIdentityRef.current = null;
                    setUser(null);
                    return;
                }

                await loadLocalProfile(restored, epoch);
            } catch (caught) {
                if (cancelled || epoch !== sessionEpochRef.current) return;
                setUser(null);
                setProfileError(profileErrorMessage(caught));
            } finally {
                if (!cancelled && epoch === sessionEpochRef.current) {
                    setIsLoading(false);
                }
            }
        })();

        return () => {
            cancelled = true;
            if (epoch === sessionEpochRef.current) {
                sessionEpochRef.current += 1;
            }
        };
    }, [loadLocalProfile]);

    const signIn = useCallback(async (mode: AuthMode) => {
        setError(null);
        setProfileError(null);
        setIsBusy(true);

        const epoch = ++sessionEpochRef.current;

        try {
            const signedIn = await signInWithAzure(mode);
            if (epoch !== sessionEpochRef.current) return;
            if (!signedIn) return;

            setIsLoading(true);
            try {
                await loadLocalProfile(signedIn, epoch);
            } catch (caught) {
                if (epoch !== sessionEpochRef.current) return;
                setUser(null);
                setProfileError(profileErrorMessage(caught));
            } finally {
                if (epoch === sessionEpochRef.current) setIsLoading(false);
            }
        } catch (caught) {
            if (epoch !== sessionEpochRef.current) return;
            setError(
                caught instanceof Error ? caught.message : i18n.t("errors.signInFailed")
            );
        } finally {
            if (epoch === sessionEpochRef.current) setIsBusy(false);
        }
    }, [loadLocalProfile]);

    const signInAsDemo = useCallback(() => {
        sessionEpochRef.current += 1;
        entraIdentityRef.current = null;
        profileRefreshLock.current = false;
        deleteAccountLock.current = false;
        setError(null);
        setProfileError(null);
        setIsLoading(false);
        setIsLoadingProfile(false);
        setUser({ ...demoUser });
    }, []);

    const signOut = useCallback(async () => {
        sessionEpochRef.current += 1;
        entraIdentityRef.current = null;
        profileRefreshLock.current = false;
        setUser(null);
        setError(null);
        setProfileError(null);
        setIsLoading(false);
        setIsLoadingProfile(false);
        await signOutOfAzure();
    }, []);

    const retryProfileLoad = useCallback(async () => {
        const identity = entraIdentityRef.current;
        if (!identity) return;

        const epoch = ++sessionEpochRef.current;
        setIsLoading(true);
        setProfileError(null);

        try {
            await loadLocalProfile(identity, epoch);
        } catch (caught) {
            if (epoch !== sessionEpochRef.current) return;
            setUser(null);
            setProfileError(profileErrorMessage(caught));
        } finally {
            if (epoch === sessionEpochRef.current) setIsLoading(false);
        }
    }, [loadLocalProfile]);

    const updateProfile = useCallback<AuthContextValue["updateProfile"]>(
        (patch) => {
            setUser((current) => {
                // Real sessions keep the last confirmed server profile until PUT succeeds.
                if (!current || current.entraId !== null) return current;
                return { ...current, ...patch };
            });
        },
        []
    );

    const applyProfile = useCallback<AuthContextValue["applyProfile"]>((profile) => {
        const identity = entraIdentityRef.current;
        if (!identity || !isUserProfile(profile)) return;

        setUser((current) => {
            if (!current || current.entraId === null) return current;
            if (profile.id !== current.id) return current;
            return userFromProfile(identity, profile);
        });
    }, []);

    const refreshProfile = useCallback(async () => {
        const identity = entraIdentityRef.current;
        if (!identity || profileRefreshLock.current) return;

        const epoch = sessionEpochRef.current;
        profileRefreshLock.current = true;

        try {
            const profile = await usersService.getProfile();
            if (epoch !== sessionEpochRef.current) return;
            applyProfile(profile);
        } catch {
            // Keep the last confirmed profile. Image expiry is retried on the next failure.
        } finally {
            if (epoch === sessionEpochRef.current) {
                profileRefreshLock.current = false;
            }
        }
    }, [applyProfile]);

    const deleteAccount = useCallback(async () => {
        if (deleteAccountLock.current) {
            throw new Error(i18n.t("errors.accountDeleteInProgress"));
        }

        const current = user;
        if (!current) return;

        deleteAccountLock.current = true;

        try {
            if (current.entraId !== null) {
                await usersService.deleteAccount();
            }

            await signOut();
        } finally {
            deleteAccountLock.current = false;
        }
    }, [signOut, user]);

    const value = useMemo(
        () => ({
            user,
            isLoading,
            isLoadingProfile,
            isBusy,
            error,
            profileError,
            isAzureConfigured,
            signIn,
            signInAsDemo,
            signOut,
            retryProfileLoad,
            updateProfile,
            applyProfile,
            refreshProfile,
            deleteAccount,
        }),
        [
            user,
            isLoading,
            isLoadingProfile,
            isBusy,
            error,
            profileError,
            signIn,
            signInAsDemo,
            signOut,
            retryProfileLoad,
            updateProfile,
            applyProfile,
            refreshProfile,
            deleteAccount,
        ]
    );

    return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
}

export function useAuth(): AuthContextValue {
    const context = useContext(AuthContext);
    if (!context) throw new Error("useAuth must be used inside AuthProvider");
    return context;
}

/** For screens that only render when signed in. */
export function useCurrentUser(): AuthUser {
    const { user } = useAuth();
    if (!user) throw new Error("No signed-in user");
    return user;
}

/** Demo sign-in has no Entra identity and must keep using local mock data. */
export function useIsDemoSession(): boolean {
    const { user } = useAuth();
    return !!user && user.entraId === null;
}
