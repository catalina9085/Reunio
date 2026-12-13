import type { ReactNode } from "react";
import { Pressable, StyleSheet, Text, View } from "react-native";
import { Ionicons } from "@expo/vector-icons";
import { router } from "expo-router";
import { useTranslation } from "react-i18next";
import { useSafeAreaInsets } from "react-native-safe-area-context";

import { colors, spacing, typography, TOUCH_TARGET } from "../constants/theme";

type Props = {
    title?: string;
    subtitle?: string;
    /** Replaces the default back behaviour (e.g. to confirm discarding a draft). */
    onBack?: () => void;
    icon?: "back" | "close";
    right?: ReactNode;
    center?: ReactNode;
};

export function ScreenHeader({
    title,
    subtitle,
    onBack,
    icon = "back",
    right,
    center,
}: Props) {
    const { t } = useTranslation();
    const insets = useSafeAreaInsets();

    function goBack() {
        if (onBack) onBack();
        else if (router.canGoBack()) router.back();
        else router.replace("/");
    }

    return (
        <View style={[styles.header, { paddingTop: insets.top + spacing.sm }]}>
            <Pressable
                onPress={goBack}
                style={styles.iconButton}
                accessibilityRole="button"
                accessibilityLabel={icon === "back" ? t("common.goBack") : t("common.close")}
            >
                <Ionicons
                    name={icon === "back" ? "chevron-back" : "close"}
                    size={24}
                    color={colors.text}
                />
            </Pressable>

            <View style={styles.titleBlock}>
                {center ?? (
                    <>
                        {title && (
                            <Text style={styles.title} numberOfLines={1}>
                                {title}
                            </Text>
                        )}
                        {subtitle && (
                            <Text style={styles.subtitle} numberOfLines={1}>
                                {subtitle}
                            </Text>
                        )}
                    </>
                )}
            </View>

            <View style={styles.right}>{right}</View>
        </View>
    );
}

const styles = StyleSheet.create({
    header: {
        flexDirection: "row",
        alignItems: "center",
        gap: spacing.sm,
        paddingHorizontal: spacing.md,
        paddingBottom: spacing.sm,
        backgroundColor: colors.background,
    },
    iconButton: {
        width: TOUCH_TARGET,
        height: TOUCH_TARGET,
        alignItems: "center",
        justifyContent: "center",
        borderRadius: TOUCH_TARGET / 2,
    },
    titleBlock: {
        flex: 1,
        alignItems: "flex-start",
    },
    title: {
        ...typography.heading,
        color: colors.text,
    },
    subtitle: {
        ...typography.caption,
        color: colors.secondaryText,
    },
    right: {
        minWidth: TOUCH_TARGET,
        alignItems: "flex-end",
        justifyContent: "center",
    },
});
