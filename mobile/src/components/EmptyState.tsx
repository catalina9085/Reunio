import { StyleSheet, Text, View } from "react-native";
import { Ionicons } from "@expo/vector-icons";
import { useTranslation } from "react-i18next";

import { colors, spacing, typography } from "../constants/theme";
import { Button } from "./Button";

type Props = {
    icon: keyof typeof Ionicons.glyphMap;
    title: string;
    message?: string;
    actionLabel?: string;
    onAction?: () => void;
    tone?: "neutral" | "error";
};

/** Used for empty lists and (with tone="error") for failed loads. */
export function EmptyState({
    icon,
    title,
    message,
    actionLabel,
    onAction,
    tone = "neutral",
}: Props) {
    const error = tone === "error";

    return (
        <View style={styles.container}>
            <View
                style={[
                    styles.iconCircle,
                    { backgroundColor: error ? colors.dangerLight : colors.primaryLight },
                ]}
            >
                <Ionicons
                    name={icon}
                    size={30}
                    color={error ? colors.danger : colors.primary}
                />
            </View>
            <Text style={styles.title}>{title}</Text>
            {message && <Text style={styles.message}>{message}</Text>}
            {actionLabel && onAction && (
                <Button
                    title={actionLabel}
                    onPress={onAction}
                    variant={error ? "primary" : "secondary"}
                    style={styles.action}
                />
            )}
        </View>
    );
}

export function ErrorState({
    message,
    onRetry,
}: {
    message?: string;
    onRetry?: () => void;
}) {
    const { t } = useTranslation();

    return (
        <EmptyState
            icon="cloud-offline-outline"
            title={t("errors.couldntLoad")}
            message={message ?? t("errors.generic")}
            actionLabel={onRetry ? t("common.tryAgain") : undefined}
            onAction={onRetry}
            tone="error"
        />
    );
}

const styles = StyleSheet.create({
    container: {
        alignItems: "center",
        paddingVertical: spacing.xxl,
        paddingHorizontal: spacing.xl,
        gap: spacing.sm,
    },
    iconCircle: {
        width: 68,
        height: 68,
        borderRadius: 34,
        alignItems: "center",
        justifyContent: "center",
        marginBottom: spacing.sm,
    },
    title: {
        ...typography.heading,
        color: colors.text,
        textAlign: "center",
    },
    message: {
        ...typography.body,
        color: colors.secondaryText,
        textAlign: "center",
    },
    action: {
        marginTop: spacing.md,
    },
});
