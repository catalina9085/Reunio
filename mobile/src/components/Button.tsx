import {
    ActivityIndicator,
    Pressable,
    StyleSheet,
    Text,
    type StyleProp,
    type ViewStyle,
} from "react-native";
import { Ionicons } from "@expo/vector-icons";

import { colors, radius, spacing, typography } from "../constants/theme";

type Variant = "primary" | "secondary" | "danger" | "ghost";

type Props = {
    title: string;
    onPress: () => void;
    variant?: Variant;
    icon?: keyof typeof Ionicons.glyphMap;
    loading?: boolean;
    disabled?: boolean;
    style?: StyleProp<ViewStyle>;
    accessibilityLabel?: string;
};

const palette: Record<
    Variant,
    { background: string; text: string; border: string }
> = {
    primary: { background: colors.primary, text: colors.white, border: colors.primary },
    secondary: { background: colors.surface, text: colors.text, border: colors.border },
    danger: { background: colors.dangerLight, text: colors.danger, border: colors.dangerLight },
    ghost: { background: "transparent", text: colors.primary, border: "transparent" },
};

export function Button({
    title,
    onPress,
    variant = "primary",
    icon,
    loading = false,
    disabled = false,
    style,
    accessibilityLabel,
}: Props) {
    const { background, text, border } = palette[variant];
    const inactive = disabled || loading;

    return (
        <Pressable
            onPress={onPress}
            disabled={inactive}
            accessibilityRole="button"
            accessibilityLabel={accessibilityLabel ?? title}
            accessibilityState={{ disabled: inactive, busy: loading }}
            style={({ pressed }) => [
                styles.button,
                { backgroundColor: background, borderColor: border },
                pressed && styles.pressed,
                disabled && styles.disabled,
                style,
            ]}
        >
            {loading ? (
                <ActivityIndicator size="small" color={text} />
            ) : (
                <>
                    {icon && <Ionicons name={icon} size={19} color={text} />}
                    <Text style={[styles.text, { color: text }]}>{title}</Text>
                </>
            )}
        </Pressable>
    );
}

const styles = StyleSheet.create({
    button: {
        minHeight: 52,
        flexDirection: "row",
        alignItems: "center",
        justifyContent: "center",
        gap: spacing.sm,
        paddingHorizontal: spacing.xl,
        borderRadius: radius.md,
        borderWidth: 1,
    },
    text: {
        ...typography.subheading,
    },
    pressed: {
        opacity: 0.85,
    },
    disabled: {
        opacity: 0.45,
    },
});
