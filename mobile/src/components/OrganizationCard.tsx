import { Linking, Pressable, StyleSheet, Text, View } from "react-native";
import { Ionicons } from "@expo/vector-icons";
import { useTranslation } from "react-i18next";

import { colors, radius, shadows, spacing, typography } from "../constants/theme";
import { useFormat } from "../i18n/useFormat";
import type { OrganizationSummary } from "../types/organizations";

type Props = {
    organization: OrganizationSummary;
    /** Makes the whole card tappable (e.g. to open details). */
    onPress?: () => void;
    /** Shows an explicit "View details" row (requires onPress). */
    showDetailsLink?: boolean;
};

export function organizationColors(type: OrganizationSummary["type"]) {
    return type === "NGO"
        ? { main: colors.ngo, light: colors.ngoLight, icon: "heart" as const }
        : { main: colors.clinic, light: colors.clinicLight, icon: "medkit" as const };
}

/** Separate from ReportCard: used for NGOs and veterinary clinics. */
export function OrganizationCard({ organization, onPress, showDetailsLink }: Props) {
    const { t } = useTranslation();
    const { formatDistance, organizationTypeLabel, openingHours } = useFormat();
    const tone = organizationColors(organization.type);
    const distance = formatDistance(organization.distanceKm);

    const content = (
        <>
            <View style={styles.headerRow}>
                <View style={[styles.iconCircle, { backgroundColor: tone.light }]}>
                    <Ionicons name={tone.icon} size={20} color={tone.main} />
                </View>
                <View style={styles.titleBlock}>
                    <Text style={styles.name} numberOfLines={1}>
                        {organization.name}
                    </Text>
                    <Text style={[styles.type, { color: tone.main }]}>
                        {organizationTypeLabel(organization.type)}
                    </Text>
                </View>
                {distance && <Text style={styles.distance}>{distance}</Text>}
            </View>

            <InfoLine icon="location-outline" text={organization.address} />
            {organization.openingHours && (
                <InfoLine icon="time-outline" text={openingHours(organization.openingHours)} />
            )}

            {organization.phone && (
                <Pressable
                    style={[styles.call, { backgroundColor: tone.light }]}
                    onPress={() => Linking.openURL(`tel:${organization.phone}`)}
                    accessibilityRole="button"
                    accessibilityLabel={t("organization.callA11y", { name: organization.name })}
                >
                    <Ionicons name="call" size={16} color={tone.main} />
                    <Text style={[styles.callText, { color: tone.main }]}>
                        {organization.phone}
                    </Text>
                </Pressable>
            )}

            {onPress && showDetailsLink && (
                <View style={styles.detailsLink}>
                    <Text style={[styles.detailsText, { color: tone.main }]}>
                        {t("organization.viewDetails")}
                    </Text>
                    <Ionicons name="chevron-forward" size={16} color={tone.main} />
                </View>
            )}
        </>
    );

    if (!onPress) return <View style={styles.card}>{content}</View>;

    return (
        <Pressable
            onPress={onPress}
            style={({ pressed }) => [styles.card, pressed && { opacity: 0.92 }]}
            accessibilityRole="link"
        >
            {content}
        </Pressable>
    );
}

function InfoLine({
    icon,
    text,
}: {
    icon: keyof typeof Ionicons.glyphMap;
    text: string;
}) {
    return (
        <View style={styles.infoRow}>
            <Ionicons name={icon} size={15} color={colors.secondaryText} />
            <Text style={styles.infoText}>{text}</Text>
        </View>
    );
}

const styles = StyleSheet.create({
    card: {
        backgroundColor: colors.surface,
        borderRadius: radius.lg,
        borderWidth: 1,
        borderColor: colors.border,
        padding: spacing.lg,
        gap: spacing.sm,
        ...shadows.card,
    },
    headerRow: {
        flexDirection: "row",
        alignItems: "center",
        gap: spacing.md,
        marginBottom: spacing.xs,
    },
    iconCircle: {
        width: 40,
        height: 40,
        borderRadius: 20,
        alignItems: "center",
        justifyContent: "center",
    },
    titleBlock: {
        flex: 1,
    },
    name: {
        ...typography.subheading,
        color: colors.text,
    },
    type: {
        ...typography.caption,
        fontWeight: "700",
    },
    distance: {
        ...typography.label,
        color: colors.secondaryText,
    },
    infoRow: {
        flexDirection: "row",
        gap: spacing.sm,
        alignItems: "flex-start",
    },
    infoText: {
        ...typography.caption,
        flex: 1,
        color: colors.secondaryText,
    },
    call: {
        flexDirection: "row",
        alignItems: "center",
        justifyContent: "center",
        gap: spacing.sm,
        minHeight: 42,
        marginTop: spacing.xs,
        borderRadius: radius.md,
    },
    callText: {
        ...typography.label,
    },
    detailsLink: {
        flexDirection: "row",
        alignItems: "center",
        justifyContent: "flex-end",
        gap: 2,
    },
    detailsText: {
        ...typography.label,
    },
});
