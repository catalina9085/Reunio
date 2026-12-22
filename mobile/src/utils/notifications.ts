import type { TFunction } from "i18next";

import type { PostSummary } from "../types/posts";
import type { AppNotification, Notification, NotificationPreferences } from "../types/social";
import type { NotificationListItem } from "../types/ui";

export function isNotificationPreferences(
    value: unknown
): value is NotificationPreferences {
    if (!value || typeof value !== "object") return false;

    const prefs = value as Record<string, unknown>;
    return (
        typeof prefs.possibleMatches === "boolean" &&
        typeof prefs.reportUpdates === "boolean" &&
        typeof prefs.activity === "boolean"
    );
}

export function asUnreadCount(value: unknown): number | null {
    if (typeof value !== "number" || !Number.isFinite(value) || value < 0) {
        return null;
    }
    return Math.floor(value);
}

export function isNotificationRead(notification: Pick<Notification, "readAt">): boolean {
    return notification.readAt != null && notification.readAt !== "";
}

function postIdOf(post: PostSummary | null | undefined): string | null {
    return typeof post?.id === "string" && post.id.trim() !== "" ? post.id : null;
}

function reportName(post: PostSummary | null | undefined, t: TFunction): string | null {
    if (!post) return null;

    const named = post.animalName?.trim();
    if (named) return named;

    if (!post.species) return null;

    return t("report.unnamed", {
        species: t(`enums.species.${post.species}`),
        speciesLower: t(`enums.speciesLower.${post.species}`),
    });
}

function postTypeLabel(post: PostSummary | null | undefined, t: TFunction): string | null {
    if (!post?.type) return null;
    return t(`enums.postType.${post.type}`);
}

function placeOf(post: PostSummary | null | undefined): string | null {
    const place = post?.locationDescription?.trim();
    return place ? place : null;
}

function apiCopy(
    notification: Notification,
    t: TFunction
): { title: string; message: string } {
    const targetName = reportName(notification.post, t);
    const relatedName = reportName(notification.relatedPost, t);
    const typeLabel = postTypeLabel(notification.post, t);
    const place = placeOf(notification.post);

    if (notification.type === "PossibleMatch") {
        const title = relatedName
            ? t("notifications.possibleMatchTitle", { name: relatedName })
            : t("notifications.possibleMatchTitleGeneric");

        if (!notification.post || !typeLabel) {
            return {
                title,
                message: t("notifications.possibleMatchMessageUnavailable"),
            };
        }

        return {
            title,
            message: place
                ? t("notifications.possibleMatchMessagePlace", { type: typeLabel, place })
                : t("notifications.possibleMatchMessage", { type: typeLabel }),
        };
    }

    if (notification.type === "Activity") {
        return {
            title: targetName
                ? t("notifications.activityTitle", { name: targetName })
                : t("notifications.activityTitleGeneric"),
            message: notification.post
                ? t("notifications.activityMessage")
                : t("notifications.activityMessageUnavailable"),
        };
    }

    if (notification.type === "ReportUpdate") {
        return {
            title: targetName
                ? t("notifications.reportUpdateTitle", { name: targetName })
                : t("notifications.reportUpdateTitleGeneric"),
            message: notification.post
                ? t("notifications.reportUpdateMessage")
                : t("notifications.reportUpdateMessageUnavailable"),
        };
    }

    return {
        title: t("notifications.genericTitle"),
        message: t("notifications.genericMessage"),
    };
}

/** Maps a mock notification to the shared list row, keeping demo copy keys. */
export function demoNotificationItem(
    notification: AppNotification,
    t: TFunction
): NotificationListItem {
    const { content } = notification;
    const title = content ? t(content.titleKey, content.params ?? {}) : notification.title;
    const message = content
        ? t(content.messageKey, content.params ?? {})
        : notification.message;

    return {
        id: notification.id,
        type: notification.type,
        title,
        message,
        createdAt: notification.createdAt,
        isRead: notification.isRead,
        targetPostId: notification.postId,
    };
}

/** Maps an API notification DTO to a localized list row. */
export function apiNotificationItem(
    notification: Notification,
    t: TFunction
): NotificationListItem {
    const copy = apiCopy(notification, t);

    return {
        id: notification.id,
        type: notification.type,
        title: copy.title,
        message: copy.message,
        createdAt: notification.createdAt,
        isRead: isNotificationRead(notification),
        targetPostId: postIdOf(notification.post),
    };
}
