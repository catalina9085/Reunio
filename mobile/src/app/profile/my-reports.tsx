import { useState } from "react";
import { ActivityIndicator, FlatList, Pressable, StyleSheet, Text, View } from "react-native";
import { Ionicons } from "@expo/vector-icons";
import { router } from "expo-router";
import { useTranslation } from "react-i18next";

import { ConfirmDialog } from "../../components/ConfirmDialog";
import { EmptyState, ErrorState } from "../../components/EmptyState";
import { FilterChip } from "../../components/FilterChip";
import { LoadingView } from "../../components/LoadingView";
import { ReportCard } from "../../components/ReportCard";
import { ScreenHeader } from "../../components/ScreenHeader";
import { colors, spacing, typography } from "../../constants/theme";
import { useIsDemoSession } from "../../context/AuthContext";
import { useToast } from "../../context/ToastContext";
import { useExpiredImageRetry } from "../../hooks/useExpiredImageRetry";
import { useFillFilteredPages, useMyPosts } from "../../hooks/useMyPosts";
import { usePostActions } from "../../hooks/usePostActions";
import { errorMessage } from "../../utils/cursor";

type Tab = "All" | "Active" | "Resolved";

export default function MyReportsScreen() {
    const { t } = useTranslation();
    const isDemo = useIsDemoSession();
    const { toggleSaved, resolvePost } = usePostActions();
    const { showToast } = useToast();
    const mine = useMyPosts();
    const onImageError = useExpiredImageRetry(mine.refresh, !isDemo);

    const [tab, setTab] = useState<Tab>("All");
    const [resolvingId, setResolvingId] = useState<string | null>(null);
    const [resolving, setResolving] = useState(false);

    const visible = mine.items.filter(
        (post) => tab === "All" || post.status === tab
    );

    useFillFilteredPages(
        visible.length,
        mine.hasMore,
        mine.status,
        mine.isLoadingMore,
        mine.loadMoreFailed,
        mine.loadMore
    );

    return (
        <View style={styles.screen}>
            <ScreenHeader
                title={t("account.myReports")}
                subtitle={t("myReports.total", { count: mine.total })}
            />

            <View style={styles.tabs}>
                {(["All", "Active", "Resolved"] as const).map((item) => (
                    <FilterChip
                        key={item}
                        label={item === "All" ? t("common.all") : t(`enums.status.${item}`)}
                        selected={tab === item}
                        onPress={() => setTab(item)}
                    />
                ))}
            </View>

            {mine.status === "loading" ? (
                <LoadingView title={t("myReports.loading")} />
            ) : mine.status === "error" ? (
                <ErrorState message={mine.error ?? undefined} onRetry={mine.retry} />
            ) : (
                <FlatList
                    data={visible}
                    keyExtractor={(item) => item.id}
                    contentContainerStyle={styles.list}
                    showsVerticalScrollIndicator={false}
                    ItemSeparatorComponent={() => <View style={{ height: spacing.lg }} />}
                    onEndReached={mine.loadMore}
                    onEndReachedThreshold={0.4}
                    refreshing={mine.isRefreshing}
                    onRefresh={mine.refresh}
                    renderItem={({ item }) => (
                        <View style={styles.block}>
                            <ReportCard
                                report={item}
                                onPress={() => router.push(`/report/${item.id}`)}
                                onToggleSave={() => {
                                    void toggleSaved(item.id, item.isSaved);
                                }}
                                onImageError={onImageError}
                            />

                            {/* Management actions live outside the card. */}
                            {item.status === "Active" ? (
                                <View style={styles.actions}>
                                    <ActionButton
                                        icon="create-outline"
                                        label={t("common.edit")}
                                        onPress={() => router.push(`/report/${item.id}/edit`)}
                                    />
                                    <ActionButton
                                        icon="checkmark-circle-outline"
                                        label={t("report.markResolved")}
                                        onPress={() => setResolvingId(item.id)}
                                    />
                                </View>
                            ) : (
                                <Text style={styles.resolvedNote}>
                                    {t("myReports.resolvedNote")}
                                </Text>
                            )}
                        </View>
                    )}
                    ListFooterComponent={
                        mine.isLoadingMore ? (
                            <ActivityIndicator style={styles.footer} color={colors.primary} />
                        ) : visible.length > 0 && !mine.hasMore ? (
                            <Text style={styles.end}>{t("common.caughtUp")}</Text>
                        ) : undefined
                    }
                    ListEmptyComponent={
                        mine.hasMore || mine.isLoadingMore ? (
                            <ActivityIndicator style={styles.footer} color={colors.primary} />
                        ) : (
                            <EmptyState
                                icon="albums-outline"
                                title={
                                    tab === "All"
                                        ? t("myReports.emptyTitle")
                                        : t(`myReports.empty${tab}`)
                                }
                                message={t("myReports.emptyMessage")}
                                actionLabel={tab === "All" ? t("myReports.publishCta") : undefined}
                                onAction={() => router.replace("/publish")}
                            />
                        )
                    }
                />
            )}

            <ConfirmDialog
                visible={resolvingId !== null}
                title={t("report.resolveTitle")}
                message={t("report.resolveMessage")}
                confirmLabel={t("report.markResolved")}
                loading={resolving}
                onCancel={() => {
                    if (!resolving) setResolvingId(null);
                }}
                onConfirm={() => {
                    if (!resolvingId || resolving) return;
                    void (async () => {
                        setResolving(true);
                        try {
                            const resolvedOk = await resolvePost(resolvingId);
                            if (!resolvedOk) return;
                            setResolvingId(null);
                            showToast(t("report.resolvedToast"));
                            void mine.refresh();
                        } catch (caught) {
                            showToast(
                                errorMessage(caught, t("errors.resolveFailed")),
                                "error"
                            );
                        } finally {
                            setResolving(false);
                        }
                    })();
                }}
            />
        </View>
    );
}

function ActionButton({
    icon,
    label,
    onPress,
}: {
    icon: keyof typeof Ionicons.glyphMap;
    label: string;
    onPress: () => void;
}) {
    return (
        <Pressable
            onPress={onPress}
            style={({ pressed }) => [styles.action, pressed && { opacity: 0.7 }]}
            accessibilityRole="button"
        >
            <Ionicons name={icon} size={17} color={colors.primary} />
            <Text style={styles.actionText}>{label}</Text>
        </Pressable>
    );
}

const styles = StyleSheet.create({
    screen: {
        flex: 1,
        backgroundColor: colors.background,
    },
    tabs: {
        flexDirection: "row",
        gap: spacing.sm,
        paddingHorizontal: spacing.lg,
        paddingBottom: spacing.md,
    },
    list: {
        paddingHorizontal: spacing.lg,
        paddingBottom: spacing.xxl,
        flexGrow: 1,
    },
    block: {
        gap: spacing.sm,
    },
    actions: {
        flexDirection: "row",
        gap: spacing.sm,
    },
    action: {
        flex: 1,
        flexDirection: "row",
        alignItems: "center",
        justifyContent: "center",
        gap: 6,
        minHeight: 44,
        borderRadius: 14,
        backgroundColor: colors.primaryLight,
    },
    actionText: {
        ...typography.label,
        color: colors.primary,
        flexShrink: 1,
        textAlign: "center",
    },
    resolvedNote: {
        ...typography.caption,
        color: colors.secondaryText,
        paddingHorizontal: spacing.sm,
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
