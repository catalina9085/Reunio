import type { UserProfile } from "../types/social";
import { isNotificationPreferences } from "./notifications";

/** True when a payload matches UserProfileDto closely enough to store in the session. */
export function isUserProfile(value: unknown): value is UserProfile {
    if (!value || typeof value !== "object") return false;

    const profile = value as Record<string, unknown>;
    return (
        typeof profile.id === "string" &&
        profile.id.trim() !== "" &&
        typeof profile.displayName === "string" &&
        (profile.email === null || typeof profile.email === "string") &&
        (profile.profileImageUrl === null || typeof profile.profileImageUrl === "string") &&
        isNotificationPreferences(profile.notificationPreferences)
    );
}

export function isRemoteImageUrl(uri: string | null | undefined): boolean {
    if (!uri) return false;
    return /^https?:\/\//i.test(uri);
}
