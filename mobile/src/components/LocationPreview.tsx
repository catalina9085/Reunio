import { Linking, Platform, Pressable, StyleSheet, Text, View } from "react-native";
import { Ionicons } from "@expo/vector-icons";
import { useTranslation } from "react-i18next";
import MapView, { Circle, Marker } from "react-native-maps";

import { colors, radius, spacing, typography } from "../constants/theme";
import i18n from "../i18n";
import type { PostType } from "../types/enums";

type Props = {
    latitude: number;
    longitude: number;
    type: PostType;
    approximate?: boolean;
    label?: string | null;
};

export function openInMaps(latitude: number, longitude: number, label?: string | null) {
    const name = encodeURIComponent(label ?? i18n.t("location.defaultMapLabel"));
    const url = Platform.select({
        ios: `http://maps.apple.com/?ll=${latitude},${longitude}&q=${name}`,
        default: `geo:${latitude},${longitude}?q=${latitude},${longitude}(${name})`,
    });

    Linking.openURL(url).catch(() => undefined);
}

/** Small read-only map for Report Details. */
export function LocationPreview({ latitude, longitude, type, approximate, label }: Props) {
    const { t } = useTranslation();
    const color = type === "Lost" ? colors.lost : colors.found;

    return (
        <View style={styles.container}>
            <MapView
                style={styles.map}
                initialRegion={{
                    latitude,
                    longitude,
                    latitudeDelta: approximate ? 0.02 : 0.008,
                    longitudeDelta: approximate ? 0.02 : 0.008,
                }}
                scrollEnabled={false}
                zoomEnabled={false}
                rotateEnabled={false}
                pitchEnabled={false}
                toolbarEnabled={false}
            >
                {approximate ? (
                    <Circle
                        center={{ latitude, longitude }}
                        radius={450}
                        strokeColor={color}
                        fillColor={`${color}33`}
                    />
                ) : (
                    <Marker coordinate={{ latitude, longitude }} pinColor={color} />
                )}
            </MapView>

            <Pressable
                style={styles.openButton}
                onPress={() => openInMaps(latitude, longitude, label)}
                accessibilityRole="button"
                accessibilityLabel={t("location.openInMapsA11y")}
            >
                <Ionicons name="navigate-outline" size={16} color={colors.primary} />
                <Text style={styles.openText}>{t("location.openInMaps")}</Text>
            </Pressable>

            {approximate && (
                <Text style={styles.note}>{t("location.approximateNote")}</Text>
            )}
        </View>
    );
}

const styles = StyleSheet.create({
    container: {
        borderRadius: radius.lg,
        overflow: "hidden",
        borderWidth: 1,
        borderColor: colors.border,
        backgroundColor: colors.surface,
    },
    map: {
        height: 170,
    },
    openButton: {
        position: "absolute",
        top: spacing.md,
        right: spacing.md,
        flexDirection: "row",
        alignItems: "center",
        gap: 6,
        paddingHorizontal: spacing.md,
        paddingVertical: spacing.sm,
        borderRadius: radius.pill,
        backgroundColor: colors.surface,
    },
    openText: {
        ...typography.label,
        color: colors.primary,
    },
    note: {
        ...typography.caption,
        color: colors.secondaryText,
        padding: spacing.md,
    },
});
