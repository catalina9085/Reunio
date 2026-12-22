import { useMemo, useState } from "react";
import { ActivityIndicator, FlatList, StyleSheet, Text, View } from "react-native";
import { Ionicons } from "@expo/vector-icons";
import { router } from "expo-router";
import { useTranslation } from "react-i18next";
import { useSafeAreaInsets } from "react-native-safe-area-context";

import { EmptyState, ErrorState } from "../../components/EmptyState";
import { FilterChip } from "../../components/FilterChip";
import { FiltersSheet } from "../../components/FiltersSheet";
import { LoadingView } from "../../components/LoadingView";
import { ReportCard } from "../../components/ReportCard";
import { SearchBar } from "../../components/SearchBar";
import { colors, spacing, typography } from "../../constants/theme";
import { useAuth, useIsDemoSession } from "../../context/AuthContext";
import { useDebounced } from "../../hooks/useDebounced";
import { useExpiredImageRetry } from "../../hooks/useExpiredImageRetry";
import { useFeed } from "../../hooks/useFeed";
import { usePostActions } from "../../hooks/usePostActions";
import {
    EMPTY_ADVANCED_FILTERS,
    countActiveAdvancedFilters,
    type AdvancedFilters,
    type TypeFilter,
} from "../../utils/filters";

export default function HomeScreen() {
    const { t } = useTranslation();
    const insets = useSafeAreaInsets();
    const { user } = useAuth();
    const isDemo = useIsDemoSession();
    const { toggleSaved } = usePostActions();

    const [search, setSearch] = useState("");
    const [type, setType] = useState<TypeFilter>("All");
    const [advanced, setAdvanced] = useState<AdvancedFilters>(EMPTY_ADVANCED_FILTERS);
    const [sheetOpen, setSheetOpen] = useState(false);

    const debouncedSearch = useDebounced(search);
    const filters = useMemo(
        () => ({ search: debouncedSearch, type, ...advanced }),
        [debouncedSearch, type, advanced]
    );

    const feed = useFeed(filters);
    const onImageError = useExpiredImageRetry(feed.refresh, !isDemo);
    const activeFilters = countActiveAdvancedFilters(advanced);
    const hasAnyFilter = activeFilters > 0 || type !== "All" || search.trim().length > 0;

    function clearAll() {
        setSearch("");
        setType("All");
        setAdvanced(EMPTY_ADVANCED_FILTERS);
    }

    const firstName = user?.displayName.split(" ")[0] ?? t("home.fallbackName");

    return (
        <View style={styles.screen}>
            <View style={[styles.top, { paddingTop: insets.top + spacing.md }]}>
                <View style={styles.headerRow}>
                    <View style={{ flex: 1 }}>
                        <Text style={styles.greeting}>{t("home.greeting", { name: firstName })}</Text>
                        <Text style={styles.heading}>{t("home.heading")}</Text>
                    </View>
                    <View style={styles.logo}>
                        <Ionicons name="paw" size={22} color={colors.white} />
                    </View>
                </View>

                <SearchBar
                    value={search}
                    onChangeText={setSearch}
                    placeholder={t("home.searchPlaceholder")}
                />

                <View style={styles.chips}>
                    <FilterChip
                        label={t("common.all")}
                        selected={type === "All"}
                        onPress={() => setType("All")}
                    />
                    <FilterChip
                        label={t("enums.postType.Lost")}
                        color={colors.lost}
                        selected={type === "Lost"}
                        onPress={() => setType("Lost")}
                    />
                    <FilterChip
                        label={t("enums.postType.Found")}
                        color={colors.found}
                        selected={type === "Found"}
                        onPress={() => setType("Found")}
                    />
                    <View style={{ flex: 1 }} />
                    <FilterChip
                        label={t("filters.title")}
                        icon="options-outline"
                        badge={activeFilters}
                        selected={false}
                        onPress={() => setSheetOpen(true)}
                    />
                </View>
            </View>

            {feed.status === "loading" ? (
                <LoadingView title={t("home.loading")} />
            ) : feed.status === "error" ? (
                <ErrorState message={feed.error ?? undefined} onRetry={feed.retry} />
            ) : (
                <FlatList
                    data={feed.items}
                    keyExtractor={(item) => item.id}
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
                    ItemSeparatorComponent={() => <View style={{ height: spacing.md }} />}
                    contentContainerStyle={styles.list}
                    showsVerticalScrollIndicator={false}
                    keyboardShouldPersistTaps="handled"
                    keyboardDismissMode="on-drag"
                    onEndReached={feed.loadMore}
                    onEndReachedThreshold={0.4}
                    refreshing={feed.isRefreshing}
                    onRefresh={feed.refresh}
                    ListHeaderComponent={
                        <Text style={styles.count}>
                            {t(hasAnyFilter ? "home.countFiltered" : "home.countNewest", {
                                count: feed.total,
                            })}
                        </Text>
                    }
                    ListFooterComponent={
                        feed.isLoadingMore ? (
                            <ActivityIndicator style={styles.footer} color={colors.primary} />
                        ) : feed.items.length > 0 && !feed.hasMore ? (
                            <Text style={styles.end}>{t("common.caughtUp")}</Text>
                        ) : undefined
                    }
                    ListEmptyComponent={
                        <EmptyState
                            icon="search-outline"
                            title={t("home.emptyTitle")}
                            message={
                                hasAnyFilter ? t("home.emptyFiltered") : t("home.emptyNone")
                            }
                            actionLabel={hasAnyFilter ? t("filters.clear") : undefined}
                            onAction={clearAll}
                        />
                    }
                />
            )}

            <FiltersSheet
                visible={sheetOpen}
                value={advanced}
                onApply={setAdvanced}
                onClose={() => setSheetOpen(false)}
            />
        </View>
    );
}

const styles = StyleSheet.create({
    screen: {
        flex: 1,
        backgroundColor: colors.background,
    },
    top: {
        paddingHorizontal: spacing.lg,
        paddingBottom: spacing.md,
        gap: spacing.md,
        backgroundColor: colors.background,
    },
    headerRow: {
        flexDirection: "row",
        alignItems: "center",
        gap: spacing.md,
    },
    greeting: {
        ...typography.caption,
        color: colors.secondaryText,
    },
    heading: {
        ...typography.largeTitle,
        color: colors.text,
    },
    logo: {
        width: 44,
        height: 44,
        borderRadius: 15,
        alignItems: "center",
        justifyContent: "center",
        backgroundColor: colors.primary,
    },
    chips: {
        flexDirection: "row",
        alignItems: "center",
        gap: spacing.sm,
    },
    list: {
        paddingHorizontal: spacing.lg,
        paddingBottom: spacing.xxl,
        flexGrow: 1,
    },
    count: {
        ...typography.caption,
        color: colors.secondaryText,
        marginBottom: spacing.md,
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
