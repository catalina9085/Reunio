import type { NotificationType } from "./enums";
import type { UserSummary } from "./posts";

/** Mirrors CommentDto. */
export interface Comment {
    id: string;
    postId: string;
    author: UserSummary;
    text: string;
    createdAt: string;
}

export interface NotificationContent {
    titleKey: string;
    messageKey: string;
    /** Values interpolated into both texts (names, places, quoted user text). */
    params?: Record<string, string>;
}

/** Mirrors NotificationDto. */
export interface AppNotification {
    id: string;
    type: NotificationType;
    title: string;
    message: string;
    /**
     * Localizable text (translation keys + values). When present it takes priority over
     * `title` / `message`, so notifications follow the selected language, even after a switch.
     * Backend notifications can keep sending plain text, which is shown unchanged.
     */
    content?: NotificationContent;
    postId: string | null;
    isRead: boolean;
    createdAt: string;
}

/** Mirrors NotificationPreferencesDto. */
export interface NotificationPreferences {
    possibleMatches: boolean;
    reportUpdates: boolean;
    activity: boolean;
}

/** Mirrors UserProfileDto. */
export interface UserProfile {
    id: string;
    displayName: string;
    email: string;
    profileImageUrl: string | null;
    notificationPreferences: NotificationPreferences;
}
