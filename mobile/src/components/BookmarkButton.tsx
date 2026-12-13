import { Pressable, StyleSheet } from "react-native";
import { Ionicons } from "@expo/vector-icons";
import { useTranslation } from "react-i18next";

import { colors, TOUCH_TARGET } from "../constants/theme";

type Props = {
    saved: boolean;
    onPress: () => void;
    size?: number;
    /** Draws a white circle behind the icon so it stays readable over photos. */
    filled?: boolean;
};

export function BookmarkButton({ saved, onPress, size = 22, filled = false }: Props) {
    const { t } = useTranslation();

    return (
        <Pressable
            onPress={onPress}
            hitSlop={6}
            accessibilityRole="button"
            accessibilityLabel={saved ? t("report.removeSaved") : t("report.save")}
            accessibilityState={{ selected: saved }}
            style={({ pressed }) => [
                styles.button,
                filled && styles.filled,
                pressed && { opacity: 0.6 },
            ]}
        >
            <Ionicons
                name={saved ? "bookmark" : "bookmark-outline"}
                size={size}
                color={saved ? colors.primary : colors.secondaryText}
            />
        </Pressable>
    );
}

const styles = StyleSheet.create({
    button: {
        width: TOUCH_TARGET - 8,
        height: TOUCH_TARGET - 8,
        alignItems: "center",
        justifyContent: "center",
        borderRadius: 999,
    },
    filled: {
        backgroundColor: colors.surface,
        borderWidth: 1,
        borderColor: colors.border,
    },
});
