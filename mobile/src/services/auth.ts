// Microsoft Entra (Azure) sign-in using the OAuth 2.0 authorization code flow
// with PKCE, through the system browser.
//
// Reunio targets Microsoft Entra External ID (the successor to Azure AD B2C
// for new tenants). Configure it with these variables in mobile/.env:
//
//   EXPO_PUBLIC_AZURE_AUTHORITY  https://<tenant-subdomain>.ciamlogin.com/<tenant-id>/v2.0
//   EXPO_PUBLIC_AZURE_CLIENT_ID  application (client) ID of the mobile app registration
//   EXPO_PUBLIC_AZURE_API_SCOPE  api://<api-client-id>/access_as_user   (the backend API scope)
//
// Register `reunio://auth` as a redirect URI (Mobile and desktop applications).

import * as AuthSession from "expo-auth-session";
import * as SecureStore from "expo-secure-store";
import * as WebBrowser from "expo-web-browser";
import { Platform } from "react-native";

import i18n from "../i18n";

WebBrowser.maybeCompleteAuthSession();

const authority = process.env.EXPO_PUBLIC_AZURE_AUTHORITY;
const clientId = process.env.EXPO_PUBLIC_AZURE_CLIENT_ID;
const apiScope = process.env.EXPO_PUBLIC_AZURE_API_SCOPE;

export const isAzureConfigured = Boolean(authority && clientId);

export type AuthMode = "signin" | "signup";

/** Microsoft Entra identity from the ID token. Used for authentication, not as the app user id. */
export interface EntraIdentity {
    /** Entra `oid`, else `sub`. */
    entraId: string;
    displayName: string;
    email: string | null;
}

export interface AuthUser {
    /** Local Reunio user id from `GET /api/users/me`. Demo mode uses the mock id. */
    id: string;
    /** Entra `oid`/`sub`. Null in demo mode. */
    entraId: string | null;
    displayName: string;
    email: string | null;
    profileImageUrl: string | null;
}

const STORAGE_KEY = "reunio.auth.session";

const redirectUri = AuthSession.makeRedirectUri({
    scheme: "reunio",
    path: "auth",
});

const scopes = [
    "openid",
    "profile",
    "email",
    "offline_access",
    ...(apiScope ? [apiScope] : []),
];

let discoveryPromise: Promise<AuthSession.DiscoveryDocument> | null = null;
let currentTokens: AuthSession.TokenResponse | null = null;

function getDiscovery() {
    if (!authority) throw new Error(i18n.t("errors.azureNotConfigured"));

    discoveryPromise ??= AuthSession.fetchDiscoveryAsync(authority);
    return discoveryPromise;
}

// --- Secure storage (SecureStore on devices, localStorage on web) ---------

async function saveSession(tokens: AuthSession.TokenResponse) {
    const value = JSON.stringify(tokens.getRequestConfig());

    if (Platform.OS === "web") {
        globalThis.localStorage?.setItem(STORAGE_KEY, value);
    } else {
        await SecureStore.setItemAsync(STORAGE_KEY, value);
    }
}

async function loadSession(): Promise<AuthSession.TokenResponse | null> {
    const value =
        Platform.OS === "web"
            ? (globalThis.localStorage?.getItem(STORAGE_KEY) ?? null)
            : await SecureStore.getItemAsync(STORAGE_KEY);

    if (!value) return null;

    try {
        return new AuthSession.TokenResponse(
            JSON.parse(value) as AuthSession.TokenResponseConfig
        );
    } catch {
        return null;
    }
}

async function clearStoredSession() {
    if (Platform.OS === "web") {
        globalThis.localStorage?.removeItem(STORAGE_KEY);
    } else {
        await SecureStore.deleteItemAsync(STORAGE_KEY);
    }
}

// --- Token helpers -----------------------------------------------------------

function decodeJwt(token: string): Record<string, unknown> {
    const payload = token.split(".")[1] ?? "";
    const base64 = payload.replace(/-/g, "+").replace(/_/g, "/");
    const padded = base64 + "=".repeat((4 - (base64.length % 4)) % 4);

    const json = decodeURIComponent(
        atob(padded)
            .split("")
            .map((char) => "%" + char.charCodeAt(0).toString(16).padStart(2, "0"))
            .join("")
    );

    return JSON.parse(json) as Record<string, unknown>;
}

function identityFromTokens(tokens: AuthSession.TokenResponse): EntraIdentity {
    const claims = tokens.idToken ? decodeJwt(tokens.idToken) : {};

    const emails = claims.emails;
    const email =
        (typeof claims.email === "string" && claims.email) ||
        (Array.isArray(emails) && typeof emails[0] === "string" && emails[0]) ||
        (typeof claims.preferred_username === "string" &&
            claims.preferred_username) ||
        null;

    const name =
        (typeof claims.name === "string" && claims.name) ||
        (email ? email.split("@")[0] : "") ||
        i18n.t("account.defaultName");

    const entraId = String(claims.oid ?? claims.sub ?? "").trim();
    if (!entraId) throw new Error(i18n.t("errors.signInFailed"));

    return {
        entraId,
        displayName: name,
        email,
    };
}

// --- Public API ----------------------------------------------------------------

/** Opens the Azure sign-in (or sign-up) page and returns the Entra identity. */
export async function signInWithAzure(mode: AuthMode): Promise<EntraIdentity | null> {
    if (!clientId) throw new Error(i18n.t("errors.azureNotConfigured"));

    const discovery = await getDiscovery();

    const request = new AuthSession.AuthRequest({
        clientId,
        scopes,
        redirectUri,
        responseType: AuthSession.ResponseType.Code,
        usePKCE: true,
        // `prompt=create` opens the sign-up page in Entra External ID.
        extraParams: mode === "signup" ? { prompt: "create" } : {},
    });

    const result = await request.promptAsync(discovery);

    if (result.type === "cancel" || result.type === "dismiss") return null;

    if (result.type !== "success") {
        const description =
            result.type === "error"
                ? (result.params.error_description ?? result.error?.message)
                : undefined;

        throw new Error(description ?? i18n.t("errors.signInFailed"));
    }

    const tokens = await AuthSession.exchangeCodeAsync(
        {
            clientId,
            code: result.params.code,
            redirectUri,
            extraParams: { code_verifier: request.codeVerifier ?? "" },
        },
        discovery
    );

    currentTokens = tokens;
    await saveSession(tokens);

    return identityFromTokens(tokens);
}

/** Restores a previous session (refreshing the token if needed). */
export async function restoreAzureSession(): Promise<EntraIdentity | null> {
    if (!isAzureConfigured || !clientId) return null;

    const stored = await loadSession();
    if (!stored) return null;

    try {
        let tokens = stored;

        if (tokens.shouldRefresh()) {
            if (!tokens.refreshToken) throw new Error(i18n.t("errors.sessionExpired"));

            const discovery = await getDiscovery();
            tokens = await AuthSession.refreshAsync(
                { clientId, refreshToken: tokens.refreshToken, scopes },
                discovery
            );
            await saveSession(tokens);
        }

        currentTokens = tokens;
        return identityFromTokens(tokens);
    } catch {
        await clearStoredSession();
        return null;
    }
}

/** Returns a valid access token for calling the Reunio API, refreshing it if required. */
export async function getValidAccessToken(): Promise<string | null> {
    if (!currentTokens || !clientId) return null;

    if (currentTokens.shouldRefresh() && currentTokens.refreshToken) {
        try {
            const discovery = await getDiscovery();
            currentTokens = await AuthSession.refreshAsync(
                {
                    clientId,
                    refreshToken: currentTokens.refreshToken,
                    scopes,
                },
                discovery
            );
            await saveSession(currentTokens);
        } catch {
            return null;
        }
    }

    return currentTokens.accessToken;
}

export async function signOutOfAzure() {
    currentTokens = null;
    await clearStoredSession();
}
