// Typed wrappers for the backend notification endpoints. Not used by the screens yet.

import { apiRequest, toQueryString } from "./api";
import type { CursorPage, CursorQuery } from "../types/common";
import type { Notification } from "../types/social";

export const notificationsService = {
    list: (query: CursorQuery = {}) =>
        apiRequest<CursorPage<Notification>>(`/api/notifications${toQueryString(query)}`),

    /** Raw JSON number used for the unread badge. */
    unreadCount: () => apiRequest<number>("/api/notifications/unread-count"),

    markRead: (id: string) =>
        apiRequest<void>(`/api/notifications/${id}/read`, { method: "POST" }),

    markAllRead: () =>
        apiRequest<void>("/api/notifications/read-all", { method: "POST" }),
};
