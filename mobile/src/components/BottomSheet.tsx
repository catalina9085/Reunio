import { useEffect, useState, type ReactNode } from "react";
import {
    Animated,
    KeyboardAvoidingView,
    Modal,
    Platform,
    Pressable,
    StyleSheet,
    Text,
    View,
} from "react-native";
import { useTranslation } from "react-i18next";
import { useSafeAreaInsets } from "react-native-safe-area-context";

import { colors, radius, spacing, typography } from "../constants/theme";

type Props = {
    visible: boolean;
    onClose: () => void;
    title?: string;
    children: ReactNode;
};

export function BottomSheet({ visible, onClose, title, children }: Props) {
    const { t } = useTranslation();
    const insets = useSafeAreaInsets();
    const [translateY] = useState(() => new Animated.Value(320));

    useEffect(() => {
        if (!visible) return;

        translateY.setValue(320);
        Animated.timing(translateY, {
            toValue: 0,
            duration: 240,
            useNativeDriver: true,
        }).start();
    }, [visible, translateY]);

    return (
        <Modal
            visible={visible}
            transparent
            animationType="fade"
            onRequestClose={onClose}
            statusBarTranslucent
        >
            <View style={styles.root}>
                <Pressable
                    style={styles.backdrop}
                    onPress={onClose}
                    accessibilityLabel={t("common.close")}
                />
                <KeyboardAvoidingView
                    behavior={Platform.OS === "ios" ? "padding" : undefined}
                >
                    <Animated.View
                        style={[
                            styles.sheet,
                            {
                                paddingBottom: Math.max(insets.bottom, spacing.lg),
                                transform: [{ translateY }],
                            },
                        ]}
                    >
                        <View style={styles.handle} />
                        {title && <Text style={styles.title}>{title}</Text>}
                        {children}
                    </Animated.View>
                </KeyboardAvoidingView>
            </View>
        </Modal>
    );
}

const styles = StyleSheet.create({
    root: {
        flex: 1,
        justifyContent: "flex-end",
    },
    backdrop: {
        ...StyleSheet.absoluteFill,
        backgroundColor: colors.overlay,
    },
    sheet: {
        backgroundColor: colors.surface,
        borderTopLeftRadius: radius.lg + 6,
        borderTopRightRadius: radius.lg + 6,
        paddingHorizontal: spacing.xl,
        paddingTop: spacing.md,
    },
    handle: {
        alignSelf: "center",
        width: 40,
        height: 4,
        borderRadius: 2,
        backgroundColor: colors.border,
        marginBottom: spacing.lg,
    },
    title: {
        ...typography.title,
        color: colors.text,
        marginBottom: spacing.lg,
    },
});
