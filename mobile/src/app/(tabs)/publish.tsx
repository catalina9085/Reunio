import { Pressable, ScrollView, StyleSheet, Text, View } from "react-native";
import { Ionicons } from "@expo/vector-icons";
import { router } from "expo-router";
import { useTranslation } from "react-i18next";
import { useSafeAreaInsets } from "react-native-safe-area-context";

import { colors, radius, shadows, spacing, typography } from "../../constants/theme";
import type { PostType } from "../../types/enums";

const STEPS: { icon: keyof typeof Ionicons.glyphMap; key: string }[] = [
    { icon: "create-outline", key: "describe" },
    { icon: "sparkles-outline", key: "aiCheck" },
    { icon: "paper-plane-outline", key: "publish" },
];

function OptionCard({
    type,
    title,
    text,
    icon,
    color,
    background,
}: {
    type: PostType;
    title: string;
    text: string;
    icon: keyof typeof Ionicons.glyphMap;
    color: string;
    background: string;
}) {
    return (
        <Pressable
            onPress={() =>
                router.push({ pathname: "/new-report/form", params: { type } })
            }
            accessibilityRole="button"
            accessibilityLabel={title}
            style={({ pressed }) => [styles.option, pressed && { opacity: 0.92 }]}
        >
            <View style={[styles.optionIcon, { backgroundColor: background }]}>
                <Ionicons name={icon} size={30} color={color} />
            </View>
            <View style={styles.optionTexts}>
                <Text style={styles.optionTitle}>{title}</Text>
                <Text style={styles.optionText}>{text}</Text>
            </View>
            <Ionicons name="chevron-forward" size={22} color={colors.secondaryText} />
        </Pressable>
    );
}

export default function PublishScreen() {
    const { t } = useTranslation();
    const insets = useSafeAreaInsets();

    return (
        <ScrollView
            style={styles.screen}
            contentContainerStyle={[styles.content, { paddingTop: insets.top + spacing.xl }]}
            showsVerticalScrollIndicator={false}
        >
            <Text style={styles.title}>{t("publish.title")}</Text>
            <Text style={styles.subtitle}>{t("publish.subtitle")}</Text>

            <OptionCard
                type="Lost"
                title={t("publish.lostTitle")}
                text={t("publish.lostText")}
                icon="search"
                color={colors.lost}
                background={colors.lostLight}
            />
            <OptionCard
                type="Found"
                title={t("publish.foundTitle")}
                text={t("publish.foundText")}
                icon="heart"
                color={colors.found}
                background={colors.foundLight}
            />

            <Text style={styles.sectionTitle}>{t("publish.howItWorks")}</Text>
            <View style={styles.steps}>
                {STEPS.map((step, index) => (
                    <View key={step.key} style={styles.step}>
                        <View style={styles.stepNumber}>
                            <Text style={styles.stepNumberText}>{index + 1}</Text>
                        </View>
                        <View style={{ flex: 1 }}>
                            <Text style={styles.stepTitle}>
                                {t(`publish.steps.${step.key}.title`)}
                            </Text>
                            <Text style={styles.stepText}>
                                {t(`publish.steps.${step.key}.text`)}
                            </Text>
                        </View>
                        <Ionicons name={step.icon} size={22} color={colors.primary} />
                    </View>
                ))}
            </View>
        </ScrollView>
    );
}

const styles = StyleSheet.create({
    screen: {
        flex: 1,
        backgroundColor: colors.background,
    },
    content: {
        paddingHorizontal: spacing.lg,
        paddingBottom: spacing.xxl,
        gap: spacing.md,
    },
    title: {
        ...typography.largeTitle,
        color: colors.text,
    },
    subtitle: {
        ...typography.body,
        color: colors.secondaryText,
        marginBottom: spacing.md,
    },
    option: {
        flexDirection: "row",
        alignItems: "center",
        gap: spacing.lg,
        padding: spacing.lg,
        borderRadius: radius.lg,
        backgroundColor: colors.surface,
        borderWidth: 1,
        borderColor: colors.border,
        ...shadows.card,
    },
    optionIcon: {
        width: 60,
        height: 60,
        borderRadius: radius.md,
        alignItems: "center",
        justifyContent: "center",
    },
    optionTexts: {
        flex: 1,
        gap: 4,
    },
    optionTitle: {
        ...typography.heading,
        color: colors.text,
    },
    optionText: {
        ...typography.caption,
        color: colors.secondaryText,
    },
    sectionTitle: {
        ...typography.heading,
        color: colors.text,
        marginTop: spacing.xl,
    },
    steps: {
        gap: spacing.sm,
    },
    step: {
        flexDirection: "row",
        alignItems: "center",
        gap: spacing.md,
        padding: spacing.md,
        borderRadius: radius.md,
        backgroundColor: colors.surface,
        borderWidth: 1,
        borderColor: colors.border,
    },
    stepNumber: {
        width: 28,
        height: 28,
        borderRadius: 14,
        alignItems: "center",
        justifyContent: "center",
        backgroundColor: colors.primaryLight,
    },
    stepNumberText: {
        color: colors.primary,
        fontWeight: "800",
        fontSize: 13,
    },
    stepTitle: {
        ...typography.label,
        color: colors.text,
    },
    stepText: {
        ...typography.caption,
        color: colors.secondaryText,
    },
});
