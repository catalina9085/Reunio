import {
    createContext,
    useCallback,
    useContext,
    useEffect,
    useMemo,
    useRef,
    useState,
    type ReactNode,
} from "react";
import { Animated, StyleSheet, Text, View } from "react-native";
import { Ionicons } from "@expo/vector-icons";
import { useSafeAreaInsets } from "react-native-safe-area-context";

import { colors, radius, shadows, spacing, typography } from "../constants/theme";

type ToastKind = "success" | "error" | "info";

interface ToastContextValue {
    showToast: (message: string, kind?: ToastKind) => void;
}

const ToastContext = createContext<ToastContextValue | null>(null);

const ICONS: Record<ToastKind, keyof typeof Ionicons.glyphMap> = {
    success: "checkmark-circle",
    error: "alert-circle",
    info: "information-circle",
};

export function ToastProvider({ children }: { children: ReactNode }) {
    const insets = useSafeAreaInsets();
    const [toast, setToast] = useState<{ message: string; kind: ToastKind } | null>(
        null
    );
    const [opacity] = useState(() => new Animated.Value(0));
    const timer = useRef<ReturnType<typeof setTimeout> | null>(null);

    const showToast = useCallback(
        (message: string, kind: ToastKind = "success") => {
            if (timer.current) clearTimeout(timer.current);

            setToast({ message, kind });
            Animated.timing(opacity, {
                toValue: 1,
                duration: 160,
                useNativeDriver: true,
            }).start();

            timer.current = setTimeout(() => {
                Animated.timing(opacity, {
                    toValue: 0,
                    duration: 220,
                    useNativeDriver: true,
                }).start(() => setToast(null));
            }, 2400);
        },
        [opacity]
    );

    useEffect(
        () => () => {
            if (timer.current) clearTimeout(timer.current);
        },
        []
    );

    const value = useMemo(() => ({ showToast }), [showToast]);

    return (
        <ToastContext.Provider value={value}>
            {children}
            {toast && (
                <Animated.View
                    pointerEvents="none"
                    style={[
                        styles.wrapper,
                        { top: insets.top + spacing.sm, opacity },
                    ]}
                >
                    <View style={styles.toast}>
                        <Ionicons
                            name={ICONS[toast.kind]}
                            size={20}
                            color={
                                toast.kind === "error"
                                    ? "#FF9C9C"
                                    : toast.kind === "success"
                                      ? "#8FE0B0"
                                      : colors.white
                            }
                        />
                        <Text style={styles.text}>{toast.message}</Text>
                    </View>
                </Animated.View>
            )}
        </ToastContext.Provider>
    );
}

export function useToast(): ToastContextValue {
    const context = useContext(ToastContext);
    if (!context) throw new Error("useToast must be used inside ToastProvider");
    return context;
}

const styles = StyleSheet.create({
    wrapper: {
        position: "absolute",
        left: spacing.lg,
        right: spacing.lg,
        alignItems: "center",
        zIndex: 100,
    },
    toast: {
        flexDirection: "row",
        alignItems: "center",
        gap: spacing.sm,
        backgroundColor: colors.text,
        paddingHorizontal: spacing.lg,
        paddingVertical: spacing.md,
        borderRadius: radius.pill,
        ...shadows.raised,
    },
    text: {
        ...typography.label,
        color: colors.white,
        flexShrink: 1,
    },
});
