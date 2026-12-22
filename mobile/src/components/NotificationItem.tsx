import { Pressable, StyleSheet, Text, View } from "react-native";
import { Ionicons } from "@expo/vector-icons";
import { useTranslation } from "react-i18next";

import { colors, radius, spacing, typography } from "../constants/theme";
import { useFormat } from "../i18n/useFormat";
import type { NotificationType } from "../types/enums";
import type { NotificationListItem } from "../types/ui";

const ICONS: Record<
    NotificationType,
    { name: keyof typeof Ionicons.glyphMap; color: string; background: string }
> = {
    PossibleMatch: { name: "sparkles", color: colors.primary, background: colors.primaryLight },
    ReportUpdate: { name: "refresh-circle", color: colors.found, background: colors.foundLight },
    Activity: { name: "chatbubble-ellipses", color: colors.clinic, background: colors.clinicLight },
};

const FALLBACK_ICON = {
    name: "notifications-outline" as const,
    color: colors.secondaryText,
    background: colors.border,
};

type Props = {
    notification: NotificationListItem;
    onPress: () => void;
};

export function NotificationItem({ notification, onPress }: Props) {
    const { t } = useTranslation();
    const { timeAgo } = useFormat();
    const icon = ICONS[notification.type] ?? FALLBACK_ICON;

    return (
        <Pressable
            onPress={onPress}
            accessibilityRole="button"
            accessibilityLabel={`${notification.isRead ? "" : `${t("notifications.unreadPrefix")} `}${notification.title}`}
            style={({ pressed }) => [
                styles.row,
                !notification.isRead && styles.unread,
                pressed && { opacity: 0.85 },
            ]}
        >
            <View style={[styles.icon, { backgroundColor: icon.background }]}>
                <Ionicons name={icon.name} size={20} color={icon.color} />
            </View>

            <View style={styles.body}>
                <View style={styles.titleRow}>
                    <Text
                        style={[styles.title, !notification.isRead && styles.titleUnread]}
                        numberOfLines={1}
                    >
                        {notification.title}
                    </Text>
                    <Text style={styles.time}>{timeAgo(notification.createdAt)}</Text>
                </View>
                <Text style={styles.message} numberOfLines={3}>
                    {notification.message}
                </Text>
            </View>

            {!notification.isRead && <View style={styles.dot} />}
        </Pressable>
    );
}

const styles = StyleSheet.create({
    row: {
        flexDirection: "row",
        alignItems: "flex-start",
        gap: spacing.md,
        padding: spacing.lg,
        backgroundColor: colors.surface,
        borderRadius: radius.lg,
        borderWidth: 1,
        borderColor: colors.border,
    },
    unread: {
        backgroundColor: "#F4FAF6",
        borderColor: "#CFE5D7",
    },
    icon: {
        width: 42,
        height: 42,
        borderRadius: 21,
        alignItems: "center",
        justifyContent: "center",
    },
    body: {
        flex: 1,
        gap: 2,
    },
    titleRow: {
        flexDirection: "row",
        alignItems: "baseline",
        justifyContent: "space-between",
        gap: spacing.sm,
    },
    title: {
        ...typography.bodyStrong,
        flex: 1,
        color: colors.text,
        fontWeight: "500",
    },
    titleUnread: {
        fontWeight: "800",
    },
    time: {
        ...typography.caption,
        color: colors.secondaryText,
    },
    message: {
        ...typography.caption,
        color: colors.secondaryText,
        lineHeight: 19,
    },
    dot: {
        width: 10,
        height: 10,
        borderRadius: 5,
        marginTop: 6,
        backgroundColor: colors.primary,
    },
});
