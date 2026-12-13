import {
    createContext,
    useCallback,
    useContext,
    useMemo,
    useState,
    type ReactNode,
} from "react";

import { initialNotifications } from "../data/mock";
import type {
    AppNotification,
    NotificationPreferences,
} from "../types/social";

interface NotificationsContextValue {
    notifications: AppNotification[];
    unreadCount: number;
    markAsRead: (id: string) => void;
    markAllAsRead: () => void;
    preferences: NotificationPreferences;
    setPreference: (key: keyof NotificationPreferences, value: boolean) => void;
}

const NotificationsContext = createContext<NotificationsContextValue | null>(
    null
);

export function NotificationsProvider({ children }: { children: ReactNode }) {
    const [notifications, setNotifications] = useState(initialNotifications);
    const [preferences, setPreferences] = useState<NotificationPreferences>({
        possibleMatches: true,
        reportUpdates: true,
        activity: true,
    });

    const markAsRead = useCallback((id: string) => {
        setNotifications((current) =>
            current.map((item) =>
                item.id === id ? { ...item, isRead: true } : item
            )
        );
    }, []);

    const markAllAsRead = useCallback(() => {
        setNotifications((current) =>
            current.map((item) => ({ ...item, isRead: true }))
        );
    }, []);

    const setPreference = useCallback(
        (key: keyof NotificationPreferences, value: boolean) =>
            setPreferences((current) => ({ ...current, [key]: value })),
        []
    );

    const value = useMemo(
        () => ({
            notifications: [...notifications].sort(
                (a, b) =>
                    new Date(b.createdAt).getTime() -
                    new Date(a.createdAt).getTime()
            ),
            unreadCount: notifications.filter((item) => !item.isRead).length,
            markAsRead,
            markAllAsRead,
            preferences,
            setPreference,
        }),
        [notifications, markAsRead, markAllAsRead, preferences, setPreference]
    );

    return (
        <NotificationsContext.Provider value={value}>
            {children}
        </NotificationsContext.Provider>
    );
}

export function useNotifications(): NotificationsContextValue {
    const context = useContext(NotificationsContext);
    if (!context) {
        throw new Error(
            "useNotifications must be used inside NotificationsProvider"
        );
    }
    return context;
}
