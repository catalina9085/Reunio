import { ScrollView, StyleSheet, Text, View } from "react-native";
import { Ionicons } from "@expo/vector-icons";
import { useTranslation } from "react-i18next";
import { useSafeAreaInsets } from "react-native-safe-area-context";

import { Button } from "../components/Button";
import { colors, radius, spacing, typography } from "../constants/theme";
import { useAuth } from "../context/AuthContext";

const HIGHLIGHTS: { icon: keyof typeof Ionicons.glyphMap; textKey: string }[] = [
    { icon: "megaphone-outline", textKey: "signIn.highlightReport" },
    { icon: "sparkles-outline", textKey: "signIn.highlightAi" },
    { icon: "map-outline", textKey: "signIn.highlightMap" },
];

export default function SignInScreen() {
    const { t } = useTranslation();
    const insets = useSafeAreaInsets();
    const { signIn, signInAsDemo, isBusy, error, isAzureConfigured } = useAuth();

    return (
        <ScrollView
            style={styles.screen}
            contentContainerStyle={[
                styles.content,
                { paddingTop: insets.top + spacing.xxl, paddingBottom: insets.bottom + spacing.xl },
            ]}
            showsVerticalScrollIndicator={false}
        >
            <View style={styles.hero}>
                <View style={styles.logo}>
                    <Ionicons name="paw" size={38} color={colors.white} />
                </View>
                <Text style={styles.brand}>Reunio</Text>
                <Text style={styles.tagline}>{t("signIn.tagline")}</Text>
            </View>

            <View style={styles.highlights}>
                {HIGHLIGHTS.map((item) => (
                    <View key={item.textKey} style={styles.highlight}>
                        <View style={styles.highlightIcon}>
                            <Ionicons name={item.icon} size={20} color={colors.primary} />
                        </View>
                        <Text style={styles.highlightText}>{t(item.textKey)}</Text>
                    </View>
                ))}
            </View>

            <View style={styles.actions}>
                {error && (
                    <View style={styles.errorBox} accessibilityLiveRegion="polite">
                        <Ionicons name="alert-circle" size={18} color={colors.danger} />
                        <Text style={styles.errorText}>{error}</Text>
                    </View>
                )}

                <Button
                    title={t("signIn.signIn")}
                    icon="log-in-outline"
                    onPress={() => signIn("signin")}
                    loading={isBusy}
                    disabled={!isAzureConfigured}
                />
                <Button
                    title={t("signIn.createAccount")}
                    variant="secondary"
                    icon="person-add-outline"
                    onPress={() => signIn("signup")}
                    disabled={!isAzureConfigured || isBusy}
                />

                {!isAzureConfigured && (
                    <View style={styles.devBox}>
                        <Text style={styles.devTitle}>{t("signIn.azureMissingTitle")}</Text>
                        <Text style={styles.devText}>{t("signIn.azureMissingText")}</Text>
                        <Button
                            title={t("signIn.demo")}
                            variant="ghost"
                            onPress={signInAsDemo}
                        />
                    </View>
                )}

                <Text style={styles.legal}>{t("signIn.legal")}</Text>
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
        paddingHorizontal: spacing.xl,
        flexGrow: 1,
        justifyContent: "space-between",
        gap: spacing.xxl,
    },
    hero: {
        alignItems: "center",
        gap: spacing.md,
    },
    logo: {
        width: 84,
        height: 84,
        borderRadius: 28,
        alignItems: "center",
        justifyContent: "center",
        backgroundColor: colors.primary,
    },
    brand: {
        ...typography.largeTitle,
        fontSize: 36,
        color: colors.text,
    },
    tagline: {
        ...typography.body,
        color: colors.secondaryText,
        textAlign: "center",
    },
    highlights: {
        gap: spacing.md,
    },
    highlight: {
        flexDirection: "row",
        alignItems: "center",
        gap: spacing.md,
        padding: spacing.md,
        backgroundColor: colors.surface,
        borderRadius: radius.md,
        borderWidth: 1,
        borderColor: colors.border,
    },
    highlightIcon: {
        width: 40,
        height: 40,
        borderRadius: 20,
        alignItems: "center",
        justifyContent: "center",
        backgroundColor: colors.primaryLight,
    },
    highlightText: {
        ...typography.bodyStrong,
        flex: 1,
        color: colors.text,
        fontWeight: "500",
    },
    actions: {
        gap: spacing.md,
    },
    errorBox: {
        flexDirection: "row",
        alignItems: "center",
        gap: spacing.sm,
        padding: spacing.md,
        borderRadius: radius.md,
        backgroundColor: colors.dangerLight,
    },
    errorText: {
        ...typography.caption,
        flex: 1,
        color: colors.danger,
        fontWeight: "600",
    },
    devBox: {
        padding: spacing.lg,
        borderRadius: radius.md,
        backgroundColor: colors.warningLight,
        gap: spacing.xs,
    },
    devTitle: {
        ...typography.label,
        color: colors.warning,
    },
    devText: {
        ...typography.caption,
        color: colors.warning,
    },
    legal: {
        ...typography.caption,
        color: colors.secondaryText,
        textAlign: "center",
    },
});
