import { StyleSheet, Text, View } from "react-native";
import { Ionicons } from "@expo/vector-icons";
import { router, useLocalSearchParams } from "expo-router";
import { useTranslation } from "react-i18next";
import { useSafeAreaInsets } from "react-native-safe-area-context";

import { Button } from "../../components/Button";
import { colors, spacing, typography } from "../../constants/theme";
import { useIsDemoSession } from "../../context/AuthContext";
import { useReports } from "../../context/ReportsContext";

function routeParam(value: string | string[] | undefined): string | undefined {
    if (Array.isArray(value)) return value[0];
    return value;
}

export default function PublishedScreen() {
    const { t } = useTranslation();
    const insets = useSafeAreaInsets();
    const { id: rawId, type: rawType } = useLocalSearchParams<{
        id?: string | string[];
        type?: string | string[];
    }>();
    const id = routeParam(rawId);
    const type = routeParam(rawType);
    const isDemo = useIsDemoSession();
    const { getPost } = useReports();
    const post = isDemo && id ? getPost(id) : undefined;
    const isLost = type ? type !== "Found" : post?.type !== "Found";
    const canView = !!id && (isDemo ? !!post : true);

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
                {canView && id && (
                    <Button
                        title={t("newReport.viewMyReport")}
                        icon="eye-outline"
                        onPress={() => {
                            router.dismissAll();
                            router.push(`/report/${id}`);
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
