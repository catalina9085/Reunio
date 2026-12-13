import { StyleSheet, Text, View } from "react-native";
import { useTranslation } from "react-i18next";

import { colors, radius, spacing, typography } from "../constants/theme";
import type { PostType } from "../types/enums";

type Props = {
    type: PostType;
    resolved?: boolean;
};

export function StatusBadge({ type, resolved = false }: Props) {
    const { t } = useTranslation();
    const isLost = type === "Lost";

    const background = resolved
        ? colors.muted
        : isLost
          ? colors.lostLight
          : colors.foundLight;

    const color = resolved
        ? colors.secondaryText
        : isLost
          ? colors.lost
          : colors.found;

    const typeLabel = t(isLost ? "status.badgeLost" : "status.badgeFound");
    const label = resolved ? `${typeLabel} · ${t("status.badgeResolved")}` : typeLabel;

    return (
        <View
            style={[styles.badge, { backgroundColor: background }]}
            accessibilityLabel={label.toLowerCase()}
        >
            <View style={[styles.dot, { backgroundColor: color }]} />
            <Text style={[styles.text, { color }]}>{label}</Text>
        </View>
    );
}

const styles = StyleSheet.create({
    badge: {
        flexDirection: "row",
        alignItems: "center",
        gap: 6,
        alignSelf: "flex-start",
        paddingHorizontal: spacing.sm + 2,
        paddingVertical: 4,
        borderRadius: radius.pill,
    },
    dot: {
        width: 6,
        height: 6,
        borderRadius: 3,
    },
    text: {
        ...typography.micro,
    },
});
