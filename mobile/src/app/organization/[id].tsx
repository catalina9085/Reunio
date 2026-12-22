import { Linking, ScrollView, StyleSheet, Text, View } from "react-native";
import { Ionicons } from "@expo/vector-icons";
import { router, useLocalSearchParams } from "expo-router";
import { useTranslation } from "react-i18next";

import { Button } from "../../components/Button";
import { EmptyState, ErrorState } from "../../components/EmptyState";
import { LoadingView } from "../../components/LoadingView";
import { openInMaps } from "../../components/LocationPreview";
import { organizationColors } from "../../components/OrganizationCard";
import { ScreenHeader } from "../../components/ScreenHeader";
import { colors, radius, spacing, typography } from "../../constants/theme";
import { useOrganizationDetails } from "../../hooks/useOrganizationDetails";
import { useFormat } from "../../i18n/useFormat";

function routeId(value: string | string[] | undefined): string | undefined {
    if (Array.isArray(value)) return value[0];
    return value;
}

export default function OrganizationDetailsScreen() {
    const { t } = useTranslation();
    const { organizationTypeLabel, openingHours } = useFormat();
    const { id: rawId } = useLocalSearchParams<{ id: string | string[] }>();
    const id = routeId(rawId);
    const details = useOrganizationDetails(id);
    const organization = details.organization;

    if (details.status === "loading") {
        return (
            <View style={styles.screen}>
                <ScreenHeader />
                <LoadingView title={t("organization.loading")} />
            </View>
        );
    }

    if (details.status === "error") {
        return (
            <View style={styles.screen}>
                <ScreenHeader />
                <ErrorState message={details.error ?? undefined} onRetry={details.retry} />
            </View>
        );
    }

    if (!organization || details.status === "notFound") {
        return (
            <View style={styles.screen}>
                <ScreenHeader />
                <EmptyState
                    icon="business-outline"
                    title={t("organization.notFound")}
                    actionLabel={t("common.goBack")}
                    onAction={() => router.back()}
                />
            </View>
        );
    }

    const tone = organizationColors(organization.type);

    const rows: {
        icon: keyof typeof Ionicons.glyphMap;
        label: string;
        value: string;
    }[] = [
        { icon: "location-outline", label: t("organization.address"), value: organization.address },
    ];

    if (organization.openingHours) {
        rows.push({
            icon: "time-outline",
            label: t("organization.openingHours"),
            value: openingHours(organization.openingHours),
        });
    }
    if (organization.phone) {
        rows.push({ icon: "call-outline", label: t("organization.phone"), value: organization.phone });
    }
    if (organization.website) {
        rows.push({
            icon: "globe-outline",
            label: t("organization.website"),
            value: organization.website,
        });
    }

    return (
        <View style={styles.screen}>
            <ScreenHeader title={organization.name} />

            <ScrollView contentContainerStyle={styles.content} showsVerticalScrollIndicator={false}>
                <View style={styles.hero}>
                    <View style={[styles.icon, { backgroundColor: tone.light }]}>
                        <Ionicons name={tone.icon} size={34} color={tone.main} />
                    </View>
                    <Text style={styles.name}>{organization.name}</Text>
                    <Text style={[styles.type, { color: tone.main }]}>
                        {organizationTypeLabel(organization.type)}
                    </Text>
                </View>

                <View style={styles.card}>
                    {rows.map((row, index) => (
                        <View key={row.label} style={[styles.row, index > 0 && styles.rowBorder]}>
                            <Ionicons name={row.icon} size={20} color={tone.main} />
                            <View style={{ flex: 1 }}>
                                <Text style={styles.label}>{row.label}</Text>
                                <Text style={styles.value}>{row.value}</Text>
                            </View>
                        </View>
                    ))}
                </View>

                <View style={styles.actions}>
                    {organization.phone && (
                        <Button
                            title={t("organization.call")}
                            icon="call"
                            onPress={() => Linking.openURL(`tel:${organization.phone}`)}
                        />
                    )}
                    <Button
                        title={t("organization.directions")}
                        variant="secondary"
                        icon="navigate-outline"
                        onPress={() =>
                            openInMaps(organization.latitude, organization.longitude, organization.name)
                        }
                    />
                    {organization.website && (
                        <Button
                            title={t("organization.visitWebsite")}
                            variant="ghost"
                            icon="open-outline"
                            onPress={() => Linking.openURL(organization.website!)}
                        />
                    )}
                </View>
            </ScrollView>
        </View>
    );
}

const styles = StyleSheet.create({
    screen: {
        flex: 1,
        backgroundColor: colors.background,
    },
    content: {
        paddingHorizontal: spacing.lg,
        paddingBottom: spacing.xxl,
        gap: spacing.xl,
    },
    hero: {
        alignItems: "center",
        gap: spacing.xs,
        paddingTop: spacing.md,
    },
    icon: {
        width: 76,
        height: 76,
        borderRadius: 38,
        alignItems: "center",
        justifyContent: "center",
        marginBottom: spacing.sm,
    },
    name: {
        ...typography.title,
        color: colors.text,
        textAlign: "center",
    },
    type: {
        ...typography.label,
    },
    card: {
        backgroundColor: colors.surface,
        borderRadius: radius.lg,
        borderWidth: 1,
        borderColor: colors.border,
        paddingHorizontal: spacing.lg,
    },
    row: {
        flexDirection: "row",
        gap: spacing.md,
        paddingVertical: spacing.md + 2,
    },
    rowBorder: {
        borderTopWidth: 1,
        borderTopColor: colors.border,
    },
    label: {
        ...typography.caption,
        color: colors.secondaryText,
    },
    value: {
        ...typography.body,
        color: colors.text,
    },
    actions: {
        gap: spacing.sm,
    },
});
