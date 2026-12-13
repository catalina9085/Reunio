import { Linking, Pressable, StyleSheet, Text, View } from "react-native";
import { Ionicons } from "@expo/vector-icons";
import { useTranslation } from "react-i18next";

import { colors, radius, spacing, typography } from "../constants/theme";
import type { PostType } from "../types/enums";

type Props = {
    latitude: number;
    longitude: number;
    type: PostType;
    approximate?: boolean;
    label?: string | null;
};

export function openInMaps(latitude: number, longitude: number) {
    Linking.openURL(
        `https://www.google.com/maps/search/?api=1&query=${latitude},${longitude}`
    ).catch(() => undefined);
}

/** Web preview: no embedded map, just a link out. */
export function LocationPreview({ latitude, longitude, type, approximate }: Props) {
    const { t } = useTranslation();
    const color = type === "Lost" ? colors.lost : colors.found;

    return (
        <Pressable
            style={styles.container}
            onPress={() => openInMaps(latitude, longitude)}
        >
            <Ionicons name="location" size={28} color={color} />
            <View style={styles.texts}>
                <Text style={styles.title}>
                    {approximate ? t("location.approximateTitle") : t("location.exactTitle")}
                </Text>
                <Text style={styles.coords}>
                    {latitude.toFixed(4)}, {longitude.toFixed(4)} · {t("location.openInMaps")}
                </Text>
            </View>
        </Pressable>
    );
}

const styles = StyleSheet.create({
    container: {
        flexDirection: "row",
        alignItems: "center",
        gap: spacing.md,
        padding: spacing.lg,
        borderRadius: radius.lg,
        borderWidth: 1,
        borderColor: colors.border,
        backgroundColor: colors.surface,
    },
    texts: {
        flex: 1,
    },
    title: {
        ...typography.label,
        color: colors.text,
    },
    coords: {
        ...typography.caption,
        color: colors.secondaryText,
    },
});
