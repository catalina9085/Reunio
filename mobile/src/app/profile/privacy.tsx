import { ScrollView, StyleSheet, Text, View } from "react-native";
import { useTranslation } from "react-i18next";

import { ScreenHeader } from "../../components/ScreenHeader";
import { colors, spacing, typography } from "../../constants/theme";

const SECTIONS = [
    "collect",
    "visibility",
    "ai",
    "notifications",
    "guidelines",
    "choices",
] as const;

export default function PrivacyScreen() {
    const { t } = useTranslation();

    return (
        <View style={styles.screen}>
            <ScreenHeader title={t("account.privacy")} />

            <ScrollView contentContainerStyle={styles.content} showsVerticalScrollIndicator={false}>
                {SECTIONS.map((section) => (
                    <View key={section} style={styles.section}>
                        <Text style={styles.title}>{t(`privacy.${section}.title`)}</Text>
                        <Text style={styles.body}>{t(`privacy.${section}.body`)}</Text>
                    </View>
                ))}
                <Text style={styles.footer}>{t("privacy.lastUpdated")}</Text>
            </ScrollView>
        </View>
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
        gap: spacing.xl,
    },
    section: {
        gap: spacing.xs + 2,
    },
    title: {
        ...typography.heading,
        color: colors.text,
    },
    body: {
        ...typography.body,
        color: colors.secondaryText,
    },
    footer: {
        ...typography.caption,
        color: colors.secondaryText,
        textAlign: "center",
    },
});
