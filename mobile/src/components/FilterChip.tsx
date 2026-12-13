import { Pressable, StyleSheet, Text, View } from "react-native";
import { Ionicons } from "@expo/vector-icons";

import { colors, radius, spacing, typography } from "../constants/theme";

type Props = {
    label: string;
    selected: boolean;
    onPress: () => void;
    /** Semantic colour of the chip when selected. Defaults to the brand colour. */
    color?: string;
    icon?: keyof typeof Ionicons.glyphMap;
    /** Small number badge, e.g. active filters. */
    badge?: number;
};

export function FilterChip({
    label,
    selected,
    onPress,
    color = colors.primary,
    icon,
    badge,
}: Props) {
    const foreground = selected ? colors.white : colors.text;

    return (
        <Pressable
            onPress={onPress}
            accessibilityRole="button"
            accessibilityState={{ selected }}
            style={({ pressed }) => [
                styles.chip,
                selected && { backgroundColor: color, borderColor: color },
                pressed && { opacity: 0.8 },
            ]}
        >
            {icon && (
                <Ionicons
                    name={icon}
                    size={16}
                    color={selected ? colors.white : color}
                />
            )}
            <Text style={[styles.label, { color: foreground }]}>{label}</Text>
            {!!badge && (
                <View style={styles.badge}>
                    <Text style={styles.badgeText}>{badge}</Text>
                </View>
            )}
        </Pressable>
    );
}

const styles = StyleSheet.create({
    chip: {
        flexDirection: "row",
        alignItems: "center",
        gap: 6,
        minHeight: 38,
        paddingHorizontal: spacing.lg,
        backgroundColor: colors.surface,
        borderWidth: 1,
        borderColor: colors.border,
        borderRadius: radius.pill,
    },
    label: {
        ...typography.label,
    },
    badge: {
        minWidth: 18,
        height: 18,
        borderRadius: 9,
        paddingHorizontal: 5,
        alignItems: "center",
        justifyContent: "center",
        backgroundColor: colors.primary,
    },
    badgeText: {
        color: colors.white,
        fontSize: 11,
        fontWeight: "800",
    },
});
