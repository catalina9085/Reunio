import {
    ActivityIndicator,
    Pressable,
    ScrollView,
    StyleSheet,
    Switch,
    Text,
    View,
} from "react-native";
import { Ionicons } from "@expo/vector-icons";
import { useTranslation } from "react-i18next";

import { ErrorState } from "../../components/EmptyState";
import { ScreenHeader } from "../../components/ScreenHeader";
import { colors, radius, spacing, typography } from "../../constants/theme";
import { useNotifications } from "../../context/NotificationsContext";
import { useToast } from "../../context/ToastContext";
import {
    SUPPORTED_LANGUAGES,
    setLanguage,
    toSupportedLanguage,
    type AppLanguage,
} from "../../i18n";
import type { NotificationPreferences } from "../../types/social";
import { errorMessage } from "../../utils/cursor";

const OPTIONS: {
    key: keyof NotificationPreferences;
    titleKey: string;
    descriptionKey: string;
}[] = [
    {
        key: "possibleMatches",
        titleKey: "common.possibleMatches",
        descriptionKey: "settings.possibleMatches.description",
    },
    {
        key: "reportUpdates",
        titleKey: "settings.reportUpdates.title",
        descriptionKey: "settings.reportUpdates.description",
    },
    {
        key: "activity",
        titleKey: "settings.activity.title",
        descriptionKey: "settings.activity.description",
    },
];

export default function SettingsScreen() {
    const { t, i18n } = useTranslation();
    const { showToast } = useToast();
    const {
        preferences,
        preferencesStatus,
        preferencesError,
        isSavingPreferences,
        setPreference,
        retryPreferences,
    } = useNotifications();

    const currentLanguage: AppLanguage =
        toSupportedLanguage(i18n.resolvedLanguage ?? i18n.language) ?? "en";

    const onToggle = async (key: keyof NotificationPreferences, value: boolean) => {
        try {
            await setPreference(key, value);
        } catch (caught) {
            showToast(
                errorMessage(caught, t("errors.preferencesSaveFailed")),
                "error"
            );
        }
    };

    return (
        <View style={styles.screen}>
            <ScreenHeader title={t("account.settings")} />

            <ScrollView contentContainerStyle={styles.content}>
                <Text style={styles.section}>{t("settings.language")}</Text>

                <View style={styles.card} accessibilityRole="radiogroup">
                    {SUPPORTED_LANGUAGES.map((language, index) => {
                        const selected = language === currentLanguage;

                        return (
                            <Pressable
                                key={language}
                                onPress={() => {
                                    if (!selected) void setLanguage(language);
                                }}
                                accessibilityRole="radio"
                                accessibilityState={{ selected }}
                                accessibilityLabel={t(`settings.languages.${language}`)}
                                style={({ pressed }) => [
                                    styles.row,
                                    index > 0 && styles.rowBorder,
                                    pressed && { opacity: 0.7 },
                                ]}
                            >
                                <Text style={[styles.title, styles.languageName]}>
                                    {t(`settings.languages.${language}`)}
                                </Text>
                                <Ionicons
                                    name={selected ? "radio-button-on" : "radio-button-off"}
                                    size={22}
                                    color={selected ? colors.primary : colors.secondaryText}
                                />
                            </Pressable>
                        );
                    })}
                </View>

                <Text style={styles.section}>{t("settings.inAppNotifications")}</Text>

                {preferencesStatus === "loading" ? (
                    <View style={styles.preferencesStatus}>
                        <ActivityIndicator color={colors.primary} />
                        <Text style={styles.note}>{t("settings.loadingPreferences")}</Text>
                    </View>
                ) : preferencesStatus === "error" || !preferences ? (
                    <ErrorState
                        message={preferencesError ?? undefined}
                        onRetry={() => void retryPreferences()}
                    />
                ) : (
                    <View style={styles.card}>
                        {OPTIONS.map((option, index) => (
                            <View
                                key={option.key}
                                style={[styles.row, index > 0 && styles.rowBorder]}
                            >
                                <View style={{ flex: 1 }}>
                                    <Text style={styles.title}>{t(option.titleKey)}</Text>
                                    <Text style={styles.description}>
                                        {t(option.descriptionKey)}
                                    </Text>
                                </View>
                                <Switch
                                    value={preferences[option.key]}
                                    onValueChange={(value) => {
                                        void onToggle(option.key, value);
                                    }}
                                    disabled={isSavingPreferences}
                                    trackColor={{ true: colors.primary, false: colors.border }}
                                    thumbColor={colors.white}
                                    accessibilityLabel={t(option.titleKey)}
                                />
                            </View>
                        ))}
                    </View>
                )}

                <Text style={styles.note}>{t("settings.pushNote")}</Text>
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
    },
    section: {
        ...typography.label,
        color: colors.secondaryText,
        textTransform: "uppercase",
        letterSpacing: 0.6,
        marginTop: spacing.md,
        marginBottom: spacing.sm,
    },
    card: {
        backgroundColor: colors.surface,
        borderRadius: radius.lg,
        borderWidth: 1,
        borderColor: colors.border,
        paddingHorizontal: spacing.lg,
    },
    row: {
        flexDirection: "row",
        alignItems: "center",
        gap: spacing.md,
        paddingVertical: spacing.lg,
    },
    rowBorder: {
        borderTopWidth: 1,
        borderTopColor: colors.border,
    },
    title: {
        ...typography.bodyStrong,
        color: colors.text,
    },
    languageName: {
        flex: 1,
    },
    description: {
        ...typography.caption,
        color: colors.secondaryText,
    },
    note: {
        ...typography.caption,
        color: colors.secondaryText,
        marginTop: spacing.lg,
        textAlign: "center",
    },
    preferencesStatus: {
        alignItems: "center",
        gap: spacing.sm,
        paddingVertical: spacing.xl,
    },
});
