import { useCallback } from "react";
import {
    ActivityIndicator,
    FlatList,
    Pressable,
    StyleSheet,
    Text,
    View,
} from "react-native";
import { router, useFocusEffect } from "expo-router";
import { useTranslation } from "react-i18next";
import { useSafeAreaInsets } from "react-native-safe-area-context";

import { EmptyState, ErrorState } from "../../components/EmptyState";
import { LoadingView } from "../../components/LoadingView";
import { NotificationItem } from "../../components/NotificationItem";
import { colors, spacing, typography } from "../../constants/theme";
import { useIsDemoSession } from "../../context/AuthContext";
import { useNotifications } from "../../context/NotificationsContext";
import { useToast } from "../../context/ToastContext";
import { errorMessage } from "../../utils/cursor";

export default function NotificationsScreen() {
    const { t } = useTranslation();
    const insets = useSafeAreaInsets();
    const isDemo = useIsDemoSession();
    const { showToast } = useToast();
    const {
        notifications,
        unreadCount,
        status,
        error,
        hasMore,
        isLoadingMore,
        isRefreshing,
        loadMore,
        refresh,
        retry,
        markAsRead,
        markAllAsRead,
    } = useNotifications();

    useFocusEffect(
        useCallback(() => {
            if (isDemo) return;
            void refresh();
        }, [isDemo, refresh])
    );

    const openNotification = useCallback(
        async (id: string, targetPostId: string | null, alreadyRead: boolean) => {
            // Opening a notification only marks it as read.
            // It never confirms a match or changes a report.
            if (!alreadyRead) {
                try {
                    await markAsRead(id);
                } catch (caught) {
                    showToast(
                        errorMessage(caught, t("errors.markReadFailed")),
                        "error"
                    );
                }
            }

            if (targetPostId) {
                router.push(`/report/${targetPostId}`);
                return;
            }

            showToast(t("notifications.reportUnavailable"), "info");
        },
        [markAsRead, showToast, t]
    );

    const onMarkAll = useCallback(async () => {
        try {
            await markAllAsRead();
        } catch (caught) {
            showToast(
                errorMessage(caught, t("errors.markAllReadFailed")),
                "error"
            );
        }
    }, [markAllAsRead, showToast, t]);

    return (
        <View style={styles.screen}>
            <View style={[styles.header, { paddingTop: insets.top + spacing.md }]}>
                <View style={{ flex: 1 }}>
                    <Text style={styles.title}>{t("tabs.notifications")}</Text>
                    <Text style={styles.subtitle}>
                        {unreadCount > 0
                            ? t("notifications.unreadCount", { count: unreadCount })
                            : t("common.caughtUp")}
                    </Text>
                </View>
                {unreadCount > 0 && (
                    <Pressable
                        onPress={() => {
                            void onMarkAll();
                        }}
                        hitSlop={8}
                        accessibilityRole="button"
                    >
                        <Text style={styles.markAll}>{t("notifications.markAllRead")}</Text>
                    </Pressable>
                )}
            </View>

            {status === "loading" ? (
                <LoadingView title={t("notifications.loading")} />
            ) : status === "error" ? (
                <ErrorState message={error ?? undefined} onRetry={() => void retry()} />
            ) : (
                <FlatList
                    data={notifications}
                    keyExtractor={(item) => item.id}
                    contentContainerStyle={styles.list}
                    showsVerticalScrollIndicator={false}
                    ItemSeparatorComponent={() => <View style={{ height: spacing.sm }} />}
                    onEndReached={isDemo ? undefined : loadMore}
                    onEndReachedThreshold={0.4}
                    refreshing={isDemo ? false : isRefreshing}
                    onRefresh={isDemo ? undefined : refresh}
                    renderItem={({ item }) => (
                        <NotificationItem
                            notification={item}
                            onPress={() => {
                                void openNotification(
                                    item.id,
                                    item.targetPostId,
                                    item.isRead
                                );
                            }}
                        />
                    )}
                    ListFooterComponent={
                        isLoadingMore ? (
                            <ActivityIndicator style={styles.footer} color={colors.primary} />
                        ) : !isDemo && notifications.length > 0 && !hasMore ? (
                            <Text style={styles.end}>{t("common.caughtUp")}</Text>
                        ) : undefined
                    }
                    ListEmptyComponent={
                        <EmptyState
                            icon="notifications-outline"
                            title={t("notifications.emptyTitle")}
                            message={t("notifications.emptyMessage")}
                        />
                    }
                />
            )}
        </View>
    );
}

const styles = StyleSheet.create({
    screen: {
        flex: 1,
        backgroundColor: colors.background,
    },
    header: {
        flexDirection: "row",
        alignItems: "flex-end",
        paddingHorizontal: spacing.lg,
        paddingBottom: spacing.md,
    },
    title: {
        ...typography.largeTitle,
        color: colors.text,
    },
    subtitle: {
        ...typography.caption,
        color: colors.secondaryText,
    },
    markAll: {
        ...typography.label,
        color: colors.primary,
        paddingBottom: spacing.xs,
    },
    list: {
        paddingHorizontal: spacing.lg,
        paddingBottom: spacing.xxl,
        flexGrow: 1,
    },
    footer: {
        paddingVertical: spacing.xl,
    },
    end: {
        ...typography.caption,
        color: colors.secondaryText,
        textAlign: "center",
        paddingVertical: spacing.xl,
    },
});
