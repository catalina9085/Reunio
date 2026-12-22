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
import { AppState } from "react-native";
import { useTranslation } from "react-i18next";

import { useAuth, useIsDemoSession } from "./AuthContext";
import { initialNotifications } from "../data/mock";
import { useCursorList, type LoadStatus } from "../hooks/useCursorList";
import i18n from "../i18n";
import { notificationsService } from "../services/notifications.service";
import { usersService } from "../services/users.service";
import type {
    AppNotification,
    Notification,
    NotificationPreferences,
} from "../types/social";
import type { NotificationListItem } from "../types/ui";
import { errorMessage } from "../utils/cursor";
import {
    apiNotificationItem,
    asUnreadCount,
    demoNotificationItem,
    isNotificationPreferences,
    isNotificationRead,
} from "../utils/notifications";

const API_PAGE_SIZE = 20;

const DEMO_PREFERENCES: NotificationPreferences = {
    possibleMatches: true,
    reportUpdates: true,
    activity: true,
};

interface NotificationsContextValue {
    notifications: NotificationListItem[];
    unreadCount: number;
    status: LoadStatus;
    error: string | null;
    hasMore: boolean;
    isLoadingMore: boolean;
    isRefreshing: boolean;
    loadMore: () => Promise<void>;
    refresh: () => Promise<void>;
    retry: () => Promise<void>;
    markAsRead: (id: string) => Promise<void>;
    markAllAsRead: () => Promise<void>;
    preferences: NotificationPreferences | null;
    preferencesStatus: LoadStatus;
    preferencesError: string | null;
    isSavingPreferences: boolean;
    setPreference: (
        key: keyof NotificationPreferences,
        value: boolean
    ) => Promise<void>;
    retryPreferences: () => Promise<void>;
}

interface DemoState {
    sessionKey: string;
    notifications: AppNotification[];
    preferences: NotificationPreferences;
}

interface ApiMetaState {
    sessionKey: string;
    unreadCount: number;
    preferences: NotificationPreferences | null;
    preferencesStatus: LoadStatus;
    preferencesError: string | null;
    isSavingPreferences: boolean;
}

const NotificationsContext = createContext<NotificationsContextValue | null>(
    null
);

function sortDemo(items: AppNotification[]): AppNotification[] {
    return [...items].sort(
        (a, b) =>
            new Date(b.createdAt).getTime() - new Date(a.createdAt).getTime()
    );
}

function emptyApiMeta(sessionKey: string, apiEnabled: boolean): ApiMetaState {
    return {
        sessionKey,
        unreadCount: 0,
        preferences: null,
        preferencesStatus: apiEnabled ? "loading" : "ready",
        preferencesError: null,
        isSavingPreferences: false,
    };
}

export function NotificationsProvider({ children }: { children: ReactNode }) {
    const { t } = useTranslation();
    const { user } = useAuth();
    const isDemo = useIsDemoSession();
    const apiEnabled = !!user && !isDemo;
    const sessionKey = user ? `${user.id}:${isDemo ? "demo" : "api"}` : "";

    const [demoState, setDemoState] = useState<DemoState>({
        sessionKey,
        notifications: initialNotifications,
        preferences: DEMO_PREFERENCES,
    });
    const [apiMeta, setApiMeta] = useState<ApiMetaState>(() =>
        emptyApiMeta(sessionKey, apiEnabled)
    );

    const sessionKeyRef = useRef(sessionKey);
    const unreadRequestId = useRef(0);
    const preferencesRequestId = useRef(0);
    const markAllLock = useRef(false);
    const markReadLocks = useRef(new Set<string>());
    const preferenceSaveLock = useRef(false);
    const listItemsRef = useRef<Notification[]>([]);
    const updateItemsRef = useRef<
        (updater: (current: Notification[]) => Notification[]) => void
    >(() => undefined);

    const fetchPage = useCallback(
        (cursor: string | null) =>
            notificationsService.list({
                cursor: cursor ?? undefined,
                limit: API_PAGE_SIZE,
            }),
        []
    );

    const list = useCursorList<Notification>(apiEnabled, sessionKey, fetchPage);

    const demoNotifications =
        demoState.sessionKey === sessionKey
            ? demoState.notifications
            : initialNotifications;
    const demoPreferences =
        demoState.sessionKey === sessionKey
            ? demoState.preferences
            : DEMO_PREFERENCES;
    const apiSession = apiMeta.sessionKey === sessionKey ? apiMeta : emptyApiMeta(sessionKey, apiEnabled);
    const [listReadyKey, setListReadyKey] = useState(sessionKey);
    if (apiEnabled && list.status === "loading" && listReadyKey !== sessionKey) {
        setListReadyKey(sessionKey);
    }
    if (!apiEnabled && listReadyKey !== sessionKey) {
        setListReadyKey(sessionKey);
    }
    const listBelongsToSession = !apiEnabled || listReadyKey === sessionKey;

    useEffect(() => {
        sessionKeyRef.current = sessionKey;
        unreadRequestId.current += 1;
        preferencesRequestId.current += 1;
        markAllLock.current = false;
        markReadLocks.current = new Set();
        preferenceSaveLock.current = false;
    }, [sessionKey]);

    useEffect(() => {
        listItemsRef.current = listBelongsToSession ? list.items : [];
        updateItemsRef.current = list.updateItems;
    }, [list.items, list.updateItems, listBelongsToSession]);

    const refreshUnreadCount = useCallback(async () => {
        if (!apiEnabled) return;

        const key = sessionKeyRef.current;
        const requestId = ++unreadRequestId.current;

        try {
            const raw = await notificationsService.unreadCount();
            if (
                key !== sessionKeyRef.current ||
                requestId !== unreadRequestId.current
            ) {
                return;
            }

            const count = asUnreadCount(raw);
            if (count === null) {
                throw new Error(i18n.t("errors.generic"));
            }

            setApiMeta((current) => ({
                ...(current.sessionKey === key ? current : emptyApiMeta(key, true)),
                sessionKey: key,
                unreadCount: count,
            }));
        } catch {
            // Keep the last confirmed badge. The next focus, refresh, or resume retries.
        }
    }, [apiEnabled]);

    const loadPreferences = useCallback(async () => {
        if (!apiEnabled) return;

        const key = sessionKeyRef.current;
        const requestId = ++preferencesRequestId.current;

        setApiMeta((current) => ({
            ...(current.sessionKey === key ? current : emptyApiMeta(key, true)),
            sessionKey: key,
            preferencesStatus: "loading",
            preferencesError: null,
        }));

        try {
            const profile = await usersService.getProfile();
            if (
                key !== sessionKeyRef.current ||
                requestId !== preferencesRequestId.current
            ) {
                return;
            }

            if (!isNotificationPreferences(profile.notificationPreferences)) {
                throw new Error(i18n.t("errors.preferencesLoadFailed"));
            }

            setApiMeta((current) => ({
                ...(current.sessionKey === key ? current : emptyApiMeta(key, true)),
                sessionKey: key,
                preferences: profile.notificationPreferences,
                preferencesStatus: "ready",
                preferencesError: null,
            }));
        } catch (caught) {
            if (
                key !== sessionKeyRef.current ||
                requestId !== preferencesRequestId.current
            ) {
                return;
            }

            setApiMeta((current) => ({
                ...(current.sessionKey === key ? current : emptyApiMeta(key, true)),
                sessionKey: key,
                preferences: null,
                preferencesStatus: "error",
                preferencesError: errorMessage(
                    caught,
                    i18n.t("errors.preferencesLoadFailed")
                ),
            }));
        }
    }, [apiEnabled]);

    useEffect(() => {
        if (!apiEnabled) return;

        // Loads unread count and preferences for the current real session.
        void refreshUnreadCount();
        void loadPreferences();
    }, [apiEnabled, sessionKey, refreshUnreadCount, loadPreferences]);

    useEffect(() => {
        if (!apiEnabled) return;

        const subscription = AppState.addEventListener("change", (state) => {
            if (state === "active") void refreshUnreadCount();
        });

        return () => subscription.remove();
    }, [apiEnabled, refreshUnreadCount]);

    const markDemoAsRead = useCallback(
        (id: string) => {
            setDemoState((current) => {
                const base =
                    current.sessionKey === sessionKey
                        ? current
                        : {
                              sessionKey,
                              notifications: initialNotifications,
                              preferences: DEMO_PREFERENCES,
                          };

                return {
                    ...base,
                    notifications: base.notifications.map((item) =>
                        item.id === id ? { ...item, isRead: true } : item
                    ),
                };
            });
        },
        [sessionKey]
    );

    const markDemoAllAsRead = useCallback(() => {
        setDemoState((current) => {
            const base =
                current.sessionKey === sessionKey
                    ? current
                    : {
                          sessionKey,
                          notifications: initialNotifications,
                          preferences: DEMO_PREFERENCES,
                      };

            return {
                ...base,
                notifications: base.notifications.map((item) => ({
                    ...item,
                    isRead: true,
                })),
            };
        });
    }, [sessionKey]);

    const markApiAsRead = useCallback(
        async (id: string) => {
            const current = listItemsRef.current.find((item) => item.id === id);
            if (current && isNotificationRead(current)) return;
            if (markReadLocks.current.has(id) || markAllLock.current) return;

            const key = sessionKeyRef.current;
            markReadLocks.current.add(id);

            try {
                await notificationsService.markRead(id);
                if (key !== sessionKeyRef.current) return;

                const readAt = new Date().toISOString();
                updateItemsRef.current((items) =>
                    items.map((item) =>
                        item.id === id ? { ...item, readAt: item.readAt ?? readAt } : item
                    )
                );
                await refreshUnreadCount();
            } finally {
                markReadLocks.current.delete(id);
            }
        },
        [refreshUnreadCount]
    );

    const markApiAllAsRead = useCallback(async () => {
        if (markAllLock.current) return;

        const key = sessionKeyRef.current;
        markAllLock.current = true;

        try {
            await notificationsService.markAllRead();
            if (key !== sessionKeyRef.current) return;

            const readAt = new Date().toISOString();
            updateItemsRef.current((items) =>
                items.map((item) => ({
                    ...item,
                    readAt: item.readAt ?? readAt,
                }))
            );
            await refreshUnreadCount();
        } finally {
            if (key === sessionKeyRef.current) {
                markAllLock.current = false;
            }
        }
    }, [refreshUnreadCount]);

    const setDemoPreference = useCallback(
        (key: keyof NotificationPreferences, value: boolean) => {
            setDemoState((current) => {
                const base =
                    current.sessionKey === sessionKey
                        ? current
                        : {
                              sessionKey,
                              notifications: initialNotifications,
                              preferences: DEMO_PREFERENCES,
                          };

                return {
                    ...base,
                    preferences: { ...base.preferences, [key]: value },
                };
            });
        },
        [sessionKey]
    );

    const setApiPreference = useCallback(
        async (key: keyof NotificationPreferences, value: boolean) => {
            if (!apiSession.preferences || apiSession.preferencesStatus !== "ready") {
                throw new Error(i18n.t("errors.preferencesLoadFailed"));
            }
            if (preferenceSaveLock.current) return;

            const session = sessionKeyRef.current;
            const next = { ...apiSession.preferences, [key]: value };
            preferenceSaveLock.current = true;
            setApiMeta((current) => ({
                ...(current.sessionKey === session
                    ? current
                    : emptyApiMeta(session, true)),
                sessionKey: session,
                isSavingPreferences: true,
            }));

            try {
                const confirmed =
                    await usersService.updateNotificationPreferences(next);
                if (session !== sessionKeyRef.current) return;

                if (!isNotificationPreferences(confirmed)) {
                    throw new Error(i18n.t("errors.preferencesSaveFailed"));
                }

                setApiMeta((current) => ({
                    ...(current.sessionKey === session
                        ? current
                        : emptyApiMeta(session, true)),
                    sessionKey: session,
                    preferences: confirmed,
                    preferencesStatus: "ready",
                    preferencesError: null,
                }));
            } finally {
                if (session === sessionKeyRef.current) {
                    preferenceSaveLock.current = false;
                    setApiMeta((current) =>
                        current.sessionKey === session
                            ? { ...current, isSavingPreferences: false }
                            : current
                    );
                }
            }
        },
        [apiSession.preferences, apiSession.preferencesStatus]
    );

    const refresh = useCallback(async () => {
        if (isDemo) return;
        if (!apiEnabled) return;

        await Promise.all([list.refresh(), refreshUnreadCount()]);
        // list.refresh is stable for a given session; the list object is recreated each render.
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [apiEnabled, isDemo, list.refresh, refreshUnreadCount]);

    const retry = useCallback(async () => {
        if (!apiEnabled) return;
        await Promise.all([list.retry(), refreshUnreadCount()]);
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [apiEnabled, list.retry, refreshUnreadCount]);

    const notifications = useMemo(() => {
        if (isDemo) {
            return sortDemo(demoNotifications).map((item) =>
                demoNotificationItem(item, t)
            );
        }

        if (!apiEnabled || !listBelongsToSession) return [];

        return list.items.map((item) => apiNotificationItem(item, t));
    }, [apiEnabled, demoNotifications, isDemo, list.items, listBelongsToSession, t]);

    const demoUnreadCount = useMemo(
        () => demoNotifications.filter((item) => !item.isRead).length,
        [demoNotifications]
    );

    const value = useMemo<NotificationsContextValue>(
        () => ({
            notifications,
            unreadCount: isDemo
                ? demoUnreadCount
                : apiEnabled
                  ? apiSession.unreadCount
                  : 0,
            status:
                isDemo || !apiEnabled
                    ? "ready"
                    : listBelongsToSession
                      ? list.status
                      : "loading",
            error: isDemo || !apiEnabled ? null : list.error,
            hasMore: apiEnabled ? list.hasMore : false,
            isLoadingMore: apiEnabled ? list.isLoadingMore : false,
            isRefreshing: apiEnabled ? list.isRefreshing : false,
            loadMore: apiEnabled ? list.loadMore : async () => undefined,
            refresh,
            retry,
            markAsRead: isDemo
                ? async (id) => markDemoAsRead(id)
                : markApiAsRead,
            markAllAsRead: isDemo
                ? async () => markDemoAllAsRead()
                : markApiAllAsRead,
            preferences: isDemo ? demoPreferences : apiSession.preferences,
            preferencesStatus:
                isDemo || !apiEnabled ? "ready" : apiSession.preferencesStatus,
            preferencesError:
                isDemo || !apiEnabled ? null : apiSession.preferencesError,
            isSavingPreferences: apiEnabled
                ? apiSession.isSavingPreferences
                : false,
            setPreference: isDemo
                ? async (key, next) => setDemoPreference(key, next)
                : setApiPreference,
            retryPreferences:
                isDemo || !apiEnabled ? async () => undefined : loadPreferences,
        }),
        [
            notifications,
            isDemo,
            demoUnreadCount,
            apiEnabled,
            apiSession.unreadCount,
            apiSession.preferences,
            apiSession.preferencesStatus,
            apiSession.preferencesError,
            apiSession.isSavingPreferences,
            listBelongsToSession,
            list.status,
            list.error,
            list.hasMore,
            list.isLoadingMore,
            list.isRefreshing,
            list.loadMore,
            refresh,
            retry,
            markDemoAsRead,
            markApiAsRead,
            markDemoAllAsRead,
            markApiAllAsRead,
            demoPreferences,
            setDemoPreference,
            setApiPreference,
            loadPreferences,
        ]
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
