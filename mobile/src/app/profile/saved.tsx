import { ActivityIndicator, FlatList, StyleSheet, Text, View } from "react-native";
import { router } from "expo-router";
import { useTranslation } from "react-i18next";

import { EmptyState, ErrorState } from "../../components/EmptyState";
import { LoadingView } from "../../components/LoadingView";
import { ReportCard } from "../../components/ReportCard";
import { ScreenHeader } from "../../components/ScreenHeader";
import { colors, spacing, typography } from "../../constants/theme";
import { useIsDemoSession } from "../../context/AuthContext";
import { useExpiredImageRetry } from "../../hooks/useExpiredImageRetry";
import { usePostActions } from "../../hooks/usePostActions";
import { useSavedPosts } from "../../hooks/useSavedPosts";

export default function SavedReportsScreen() {
    const { t } = useTranslation();
    const isDemo = useIsDemoSession();
    const { toggleSaved } = usePostActions();
    const saved = useSavedPosts();
    const onImageError = useExpiredImageRetry(saved.refresh, !isDemo);

    return (
        <View style={styles.screen}>
            <ScreenHeader
                title={t("account.saved")}
                subtitle={t("saved.count", { count: saved.total })}
            />

            {saved.status === "loading" ? (
                <LoadingView title={t("saved.loading")} />
            ) : saved.status === "error" ? (
                <ErrorState message={saved.error ?? undefined} onRetry={saved.retry} />
            ) : (
                <FlatList
                    data={saved.items}
                    keyExtractor={(item) => item.id}
                    contentContainerStyle={styles.list}
                    showsVerticalScrollIndicator={false}
                    ItemSeparatorComponent={() => <View style={{ height: spacing.md }} />}
                    onEndReached={saved.loadMore}
                    onEndReachedThreshold={0.4}
                    refreshing={saved.isRefreshing}
                    onRefresh={saved.refresh}
                    renderItem={({ item }) => (
                        <ReportCard
                            report={item}
                            onPress={() => router.push(`/report/${item.id}`)}
                            onToggleSave={() => {
                                void toggleSaved(item.id, item.isSaved);
                            }}
                            onImageError={onImageError}
                        />
                    )}
                    ListFooterComponent={
                        saved.isLoadingMore ? (
                            <ActivityIndicator style={styles.footer} color={colors.primary} />
                        ) : saved.items.length > 0 && !saved.hasMore ? (
                            <Text style={styles.end}>{t("common.caughtUp")}</Text>
                        ) : undefined
                    }
                    ListEmptyComponent={
                        <EmptyState
                            icon="bookmark-outline"
                            title={t("saved.emptyTitle")}
                            message={t("saved.emptyMessage")}
                            actionLabel={t("saved.browse")}
                            onAction={() => router.replace("/")}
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
