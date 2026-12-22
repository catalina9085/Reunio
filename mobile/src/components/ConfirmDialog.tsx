import { Modal, Pressable, StyleSheet, Text, View } from "react-native";
import { useTranslation } from "react-i18next";

import { colors, radius, shadows, spacing, typography } from "../constants/theme";
import { Button } from "./Button";

type Props = {
    visible: boolean;
    title: string;
    message: string;
    confirmLabel: string;
    cancelLabel?: string;
    destructive?: boolean;
    loading?: boolean;
    onConfirm: () => void;
    onCancel: () => void;
};

export function ConfirmDialog({
    visible,
    title,
    message,
    confirmLabel,
    cancelLabel,
    destructive = false,
    loading = false,
    onConfirm,
    onCancel,
}: Props) {
    const { t } = useTranslation();

    return (
        <Modal
            visible={visible}
            transparent
            animationType="fade"
            onRequestClose={loading ? undefined : onCancel}
            statusBarTranslucent
        >
            <View style={styles.root}>
                <Pressable
                    style={styles.backdrop}
                    onPress={loading ? undefined : onCancel}
                />
                <View style={styles.dialog} accessibilityViewIsModal>
                    <Text style={styles.title}>{title}</Text>
                    <Text style={styles.message}>{message}</Text>
                    <View style={styles.actions}>
                        <Button
                            title={cancelLabel ?? t("common.cancel")}
                            variant="secondary"
                            onPress={onCancel}
                            disabled={loading}
                            style={styles.action}
                        />
                        <Button
                            title={confirmLabel}
                            variant={destructive ? "danger" : "primary"}
                            onPress={onConfirm}
                            loading={loading}
                            style={styles.action}
                        />
                    </View>
                </View>
            </View>
        </Modal>
    );
}

const styles = StyleSheet.create({
    root: {
        flex: 1,
        alignItems: "center",
        justifyContent: "center",
        padding: spacing.xl,
    },
    backdrop: {
        ...StyleSheet.absoluteFill,
        backgroundColor: colors.overlay,
    },
    dialog: {
        width: "100%",
        maxWidth: 380,
        backgroundColor: colors.surface,
        borderRadius: radius.lg,
        padding: spacing.xl,
        ...shadows.raised,
    },
    title: {
        ...typography.heading,
        color: colors.text,
        marginBottom: spacing.sm,
    },
    message: {
        ...typography.body,
        color: colors.secondaryText,
        marginBottom: spacing.xl,
    },
    actions: {
        flexDirection: "row",
        gap: spacing.md,
    },
    action: {
        flex: 1,
        paddingHorizontal: spacing.md,
    },
});
