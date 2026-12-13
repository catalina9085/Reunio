import { FlatList, StyleSheet, View } from "react-native";
import { router } from "expo-router";
import { useTranslation } from "react-i18next";

import { EmptyState } from "../../components/EmptyState";
import { ReportCard } from "../../components/ReportCard";
import { ScreenHeader } from "../../components/ScreenHeader";
import { colors, spacing } from "../../constants/theme";
import { useReports } from "../../context/ReportsContext";

export default function SavedReportsScreen() {
    const { t } = useTranslation();
    const { posts, toggleSaved } = useReports();
    const saved = posts.filter((post) => post.isSaved);

    return (
        <View style={styles.screen}>
            <ScreenHeader
                title={t("account.saved")}
                subtitle={t("saved.count", { count: saved.length })}
            />

            <FlatList
                data={saved}
                keyExtractor={(item) => item.id}
                contentContainerStyle={styles.list}
                showsVerticalScrollIndicator={false}
                ItemSeparatorComponent={() => <View style={{ height: spacing.md }} />}
                renderItem={({ item }) => (
                    <ReportCard
                        report={item}
                        onPress={() => router.push(`/report/${item.id}`)}
                        onToggleSave={() => toggleSaved(item.id)}
                    />
                )}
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
});
