// Typed wrappers for the backend user endpoints. Not used by the screens yet.

import { apiRequest } from "./api";
import type {
    NotificationPreferences,
    UserProfile,
} from "../types/social";

export const usersService = {
    /** First call after sign-in: creates the local user row if it does not exist. */
    getProfile: () => apiRequest<UserProfile>("/api/users/me"),

    /**
     * Multipart/form-data: `displayName` (required), optional `profileImage` file part,
     * optional `removeProfileImage`. Do not send JSON; the API returns 415 for a JSON body.
     */
    updateProfile: (form: FormData) =>
        apiRequest<UserProfile>("/api/users/me", {
            method: "PUT",
            body: form,
        }),

    deleteAccount: () =>
        apiRequest<void>("/api/users/me", { method: "DELETE" }),

    updateNotificationPreferences: (request: NotificationPreferences) =>
        apiRequest<NotificationPreferences>("/api/users/me/notification-preferences", {
            method: "PUT",
            body: JSON.stringify(request),
        }),
};
