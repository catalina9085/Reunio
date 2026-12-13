import { useState } from "react";
import {
    ActivityIndicator,
    Pressable,
    StyleSheet,
    Text,
    TextInput,
    View,
} from "react-native";
import { Ionicons } from "@expo/vector-icons";
import { useTranslation } from "react-i18next";
import { useSafeAreaInsets } from "react-native-safe-area-context";

import { colors, radius, spacing, typography } from "../constants/theme";

const MAX_LENGTH = 500;

type Props = {
    /** Should resolve once the comment is saved; throw to show an error. */
    onSubmit: (text: string) => Promise<void>;
};

export function CommentComposer({ onSubmit }: Props) {
    const { t } = useTranslation();
    const insets = useSafeAreaInsets();
    const [text, setText] = useState("");
    const [sending, setSending] = useState(false);
    const [error, setError] = useState<string | null>(null);

    const trimmed = text.trim();
    const tooLong = text.length > MAX_LENGTH;
    const canSend = trimmed.length > 0 && !tooLong && !sending;

    async function send() {
        if (!canSend) return;

        setSending(true);
        setError(null);

        try {
            await onSubmit(trimmed);
            setText("");
        } catch (caught) {
            setError(caught instanceof Error ? caught.message : t("errors.commentSendFailed"));
        } finally {
            setSending(false);
        }
    }

    return (
        <View
            style={[
                styles.container,
                { paddingBottom: Math.max(insets.bottom, spacing.sm) },
            ]}
        >
            {error && (
                <Text style={styles.error} accessibilityLiveRegion="polite">
                    {error}
                </Text>
            )}
            {tooLong && (
                <Text style={styles.error}>
                    {t("comments.tooLong", { max: MAX_LENGTH, current: text.length })}
                </Text>
            )}

            <View style={styles.row}>
                <TextInput
                    style={styles.input}
                    value={text}
                    onChangeText={setText}
                    placeholder={t("comments.placeholder")}
                    placeholderTextColor={colors.secondaryText}
                    multiline
                    editable={!sending}
                    accessibilityLabel={t("comments.writeA11y")}
                />
                <Pressable
                    onPress={send}
                    disabled={!canSend}
                    style={[styles.send, !canSend && styles.sendDisabled]}
                    accessibilityRole="button"
                    accessibilityLabel={t("comments.sendA11y")}
                    accessibilityState={{ disabled: !canSend, busy: sending }}
                >
                    {sending ? (
                        <ActivityIndicator size="small" color={colors.white} />
                    ) : (
                        <Ionicons name="send" size={18} color={colors.white} />
                    )}
                </Pressable>
            </View>
        </View>
    );
}

const styles = StyleSheet.create({
    container: {
        paddingHorizontal: spacing.lg,
        paddingTop: spacing.sm,
        backgroundColor: colors.surface,
        borderTopWidth: 1,
        borderTopColor: colors.border,
    },
    row: {
        flexDirection: "row",
        alignItems: "flex-end",
        gap: spacing.sm,
    },
    input: {
        ...typography.body,
        flex: 1,
        minHeight: 44,
        maxHeight: 120,
        paddingHorizontal: spacing.lg,
        paddingTop: spacing.md - 1,
        paddingBottom: spacing.md - 1,
        color: colors.text,
        backgroundColor: colors.background,
        borderRadius: radius.lg,
    },
    send: {
        width: 44,
        height: 44,
        borderRadius: 22,
        alignItems: "center",
        justifyContent: "center",
        backgroundColor: colors.primary,
    },
    sendDisabled: {
        backgroundColor: colors.border,
    },
    error: {
        ...typography.caption,
        color: colors.danger,
        marginBottom: spacing.xs,
        fontWeight: "600",
    },
});
