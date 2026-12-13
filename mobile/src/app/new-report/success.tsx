import { StyleSheet, Text, View } from "react-native";
import { Ionicons } from "@expo/vector-icons";
import { router, useLocalSearchParams } from "expo-router";
import { useTranslation } from "react-i18next";
import { useSafeAreaInsets } from "react-native-safe-area-context";

import { Button } from "../../components/Button";
import { colors, spacing, typography } from "../../constants/theme";
import { useReports } from "../../context/ReportsContext";

export default function PublishedScreen() {
    const { t } = useTranslation();
    const insets = useSafeAreaInsets();
    const { id } = useLocalSearchParams<{ id?: string }>();
    const { getPost } = useReports();
    const post = id ? getPost(id) : undefined;
    const isLost = post?.type !== "Found";

    return (
        <View
            style={[
                styles.screen,
                { paddingTop: insets.top + spacing.xxl, paddingBottom: insets.bottom + spacing.lg },
            ]}
        >
            <View style={styles.center}>
                <View style={styles.check}>
                    <Ionicons name="checkmark" size={46} color={colors.white} />
                </View>
                <Text style={styles.title}>{t("newReport.successTitle")}</Text>
                <Text style={styles.text}>
                    {isLost ? t("newReport.successLost") : t("newReport.successFound")}
                </Text>
            </View>

            <View style={styles.actions}>
                {post && (
                    <Button
                        title={t("newReport.viewMyReport")}
                        icon="eye-outline"
                        onPress={() => {
                            router.dismissAll();
                            router.push(`/report/${post.id}`);
                        }}
                    />
                )}
                <Button
                    title={t("newReport.backHome")}
                    variant="secondary"
                    onPress={() => router.dismissAll()}
                />
            </View>
        </View>
    );
}

const styles = StyleSheet.create({
    screen: {
        flex: 1,
        paddingHorizontal: spacing.xl,
        justifyContent: "space-between",
        backgroundColor: colors.background,
    },
    center: {
        flex: 1,
        alignItems: "center",
        justifyContent: "center",
        gap: spacing.md,
    },
    check: {
        width: 96,
        height: 96,
        borderRadius: 48,
        alignItems: "center",
        justifyContent: "center",
        backgroundColor: colors.primary,
        marginBottom: spacing.md,
    },
    title: {
        ...typography.largeTitle,
        color: colors.text,
        textAlign: "center",
    },
    text: {
        ...typography.body,
        color: colors.secondaryText,
        textAlign: "center",
    },
    actions: {
        gap: spacing.md,
    },
});
