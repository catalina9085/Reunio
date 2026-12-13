import { StyleSheet, Text, View } from "react-native";
import { Ionicons } from "@expo/vector-icons";
import { useTranslation } from "react-i18next";

import { colors, spacing, typography } from "../../constants/theme";

const LEGEND = [
    { labelKey: "enums.postType.Lost", color: colors.lost },
    { labelKey: "enums.postType.Found", color: colors.found },
    { labelKey: "map.ngos", color: colors.ngo },
    { labelKey: "map.clinics", color: colors.clinic },
];

/** Web preview only: the interactive map runs in the iOS and Android app. */
export default function MapScreen() {
    const { t } = useTranslation();

    return (
        <View style={styles.container}>
            <Ionicons name="map-outline" size={48} color={colors.primary} />
            <Text style={styles.title}>{t("tabs.map")}</Text>
            <Text style={styles.text}>{t("map.webNotice")}</Text>
            <View style={styles.legend}>
                {LEGEND.map((item) => (
                    <View key={item.labelKey} style={styles.legendItem}>
                        <View style={[styles.dot, { backgroundColor: item.color }]} />
                        <Text style={styles.legendText}>{t(item.labelKey)}</Text>
                    </View>
                ))}
            </View>
        </View>
    );
}

const styles = StyleSheet.create({
    container: {
        flex: 1,
        alignItems: "center",
        justifyContent: "center",
        gap: spacing.md,
        padding: spacing.xl,
        backgroundColor: colors.background,
    },
    title: {
        ...typography.title,
        color: colors.text,
    },
    text: {
        ...typography.body,
        color: colors.secondaryText,
        textAlign: "center",
    },
    legend: {
        flexDirection: "row",
        gap: spacing.lg,
        marginTop: spacing.md,
    },
    legendItem: {
        flexDirection: "row",
        alignItems: "center",
        gap: spacing.xs + 2,
    },
    dot: {
        width: 10,
        height: 10,
        borderRadius: 5,
    },
    legendText: {
        ...typography.label,
        color: colors.text,
    },
});
