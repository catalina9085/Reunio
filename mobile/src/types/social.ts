import type { NotificationType } from "./enums";
import type { PostSummary, UserSummary } from "./posts";

/** Mirrors CommentDto. */
export interface Comment {
    id: string;
    postId: string;
    author: UserSummary;
    text: string;
    createdAt: string;
}

/** Mirrors CreateCommentRequestDto. */
export interface CreateCommentRequest {
    text: string;
}

/** Mirrors NotificationDto. The app builds localized wording from `type` and the nested posts. */
export interface Notification {
    id: string;
    type: NotificationType;
    /** The post to open when the notification is tapped (for PossibleMatch: the newly published post). */
    post: PostSummary;
    /** For PossibleMatch: the recipient's own report that may match. */
    relatedPost: PostSummary | null;
    createdAt: string;
    /** Null means unread. */
    readAt: string | null;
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
    email: string | null;
    profileImageUrl: string | null;
    notificationPreferences: NotificationPreferences;
}

/**
 * Mirrors UpdateProfileRequestDto. Sent as multipart/form-data with an optional `profileImage`
 * file part. Photo and `removeProfileImage` together are rejected by the API.
 */
export interface UpdateProfileRequest {
    displayName: string;
    removeProfileImage?: boolean;
}

/**
 * Mock / in-app notification used by the current screens.
 * Distinct from the API `Notification` DTO, which has no title, message, postId or isRead.
 */
export interface NotificationContent {
    titleKey: string;
    messageKey: string;
    /** Values interpolated into both texts (names, places, quoted user text). */
    params?: Record<string, string>;
}

export interface AppNotification {
    id: string;
    type: NotificationType;
    title: string;
    message: string;
    /**
     * Localizable text (translation keys + values). When present it takes priority over
     * `title` / `message`, so notifications follow the selected language, even after a switch.
     */
    content?: NotificationContent;
    postId: string | null;
    isRead: boolean;
    createdAt: string;
}
