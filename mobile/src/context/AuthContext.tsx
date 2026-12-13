import {
    createContext,
    useCallback,
    useContext,
    useEffect,
    useMemo,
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
} from "../services/auth";

interface AuthContextValue {
    user: AuthUser | null;
    isLoading: boolean;
    isBusy: boolean;
    error: string | null;
    isAzureConfigured: boolean;
    signIn: (mode: AuthMode) => Promise<void>;
    signInAsDemo: () => void;
    signOut: () => Promise<void>;
    updateProfile: (
        patch: Partial<Pick<AuthUser, "displayName" | "profileImageUrl">>
    ) => void;
}

const AuthContext = createContext<AuthContextValue | null>(null);

export function AuthProvider({ children }: { children: ReactNode }) {
    const [user, setUser] = useState<AuthUser | null>(null);
    const [isLoading, setIsLoading] = useState(isAzureConfigured);
    const [isBusy, setIsBusy] = useState(false);
    const [error, setError] = useState<string | null>(null);

    useEffect(() => {
        registerTokenProvider(getValidAccessToken);

        if (!isAzureConfigured) return;

        let cancelled = false;

        restoreAzureSession()
            .then((restored) => {
                if (!cancelled) setUser(restored);
            })
            .finally(() => {
                if (!cancelled) setIsLoading(false);
            });

        return () => {
            cancelled = true;
        };
    }, []);

    const signIn = useCallback(async (mode: AuthMode) => {
        setError(null);
        setIsBusy(true);

        try {
            const signedIn = await signInWithAzure(mode);
            if (signedIn) setUser(signedIn);
        } catch (caught) {
            setError(
                caught instanceof Error ? caught.message : i18n.t("errors.signInFailed")
            );
        } finally {
            setIsBusy(false);
        }
    }, []);

    const signInAsDemo = useCallback(() => {
        setError(null);
        setUser({ ...demoUser });
    }, []);

    const signOut = useCallback(async () => {
        await signOutOfAzure();
        setUser(null);
    }, []);

    const updateProfile = useCallback<AuthContextValue["updateProfile"]>(
        (patch) => {
            setUser((current) => (current ? { ...current, ...patch } : current));
        },
        []
    );

    const value = useMemo(
        () => ({
            user,
            isLoading,
            isBusy,
            error,
            isAzureConfigured,
            signIn,
            signInAsDemo,
            signOut,
            updateProfile,
        }),
        [user, isLoading, isBusy, error, signIn, signInAsDemo, signOut, updateProfile]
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
