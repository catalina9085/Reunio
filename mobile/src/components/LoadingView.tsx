import { ActivityIndicator, StyleSheet, Text, View } from "react-native";
import { useTranslation } from "react-i18next";

import { colors, spacing, typography } from "../constants/theme";

type Props = {
    title?: string;
    message?: string;
};

export function LoadingView({ title, message }: Props) {
    const { t } = useTranslation();

    return (
        <View style={styles.container} accessibilityRole="progressbar">
            <ActivityIndicator size="large" color={colors.primary} />
            <Text style={styles.title}>{title ?? t("common.loading")}</Text>
            {message && <Text style={styles.message}>{message}</Text>}
        </View>
    );
}

const styles = StyleSheet.create({
    container: {
        flex: 1,
        alignItems: "center",
        justifyContent: "center",
        gap: spacing.md,
        padding: spacing.xxl,
    },
    title: {
        ...typography.subheading,
        color: colors.text,
        textAlign: "center",
    },
    message: {
        ...typography.body,
        color: colors.secondaryText,
        textAlign: "center",
    },
});
