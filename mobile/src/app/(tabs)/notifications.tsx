import { FlatList, Pressable, StyleSheet, Text, View } from "react-native";
import { router } from "expo-router";
import { useTranslation } from "react-i18next";
import { useSafeAreaInsets } from "react-native-safe-area-context";

import { EmptyState } from "../../components/EmptyState";
import { NotificationItem } from "../../components/NotificationItem";
import { colors, spacing, typography } from "../../constants/theme";
import { useNotifications } from "../../context/NotificationsContext";

export default function NotificationsScreen() {
    const { t } = useTranslation();
    const insets = useSafeAreaInsets();
    const { notifications, unreadCount, markAsRead, markAllAsRead } = useNotifications();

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
                        onPress={markAllAsRead}
                        hitSlop={8}
                        accessibilityRole="button"
                    >
                        <Text style={styles.markAll}>{t("notifications.markAllRead")}</Text>
                    </Pressable>
                )}
            </View>

            <FlatList
                data={notifications}
                keyExtractor={(item) => item.id}
                contentContainerStyle={styles.list}
                showsVerticalScrollIndicator={false}
                ItemSeparatorComponent={() => <View style={{ height: spacing.sm }} />}
                renderItem={({ item }) => (
                    <NotificationItem
                        notification={item}
                        onPress={() => {
                            // Opening a notification only marks it as read.
                            // It never confirms a match or changes a report.
                            markAsRead(item.id);
                            if (item.postId) router.push(`/report/${item.postId}`);
                        }}
                    />
                )}
                ListEmptyComponent={
                    <EmptyState
                        icon="notifications-outline"
                        title={t("notifications.emptyTitle")}
                        message={t("notifications.emptyMessage")}
                    />
                }
            />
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
});
