import { Pressable, StyleSheet, Text, View } from "react-native";
import { Ionicons } from "@expo/vector-icons";
import { Image } from "expo-image";
import { useTranslation } from "react-i18next";

import { colors, radius, shadows, spacing, typography } from "../constants/theme";
import { useFormat } from "../i18n/useFormat";
import type { AppPostSummary } from "../types/ui";
import { authorDisplayName } from "../utils/authors";
import { Avatar } from "./Avatar";
import { BookmarkButton } from "./BookmarkButton";
import { StatusBadge } from "./StatusBadge";

type Props = {
    report: AppPostSummary;
    onPress: () => void;
    onToggleSave: () => void;
    onImageError?: () => void;
};

/**
 * The one and only design for an animal report. It is used on Home, Map,
 * My Reports, Saved and the AI results, so it must stay context-free: the
 * only action besides opening it is the bookmark.
 */
export function ReportCard({ report, onPress, onToggleSave, onImageError }: Props) {
    const resolved = report.status === "Resolved";
    const { t } = useTranslation();
    const { formatDate, speciesLabel, speciesLabelLower, postTypeLabel } = useFormat();
    const species = speciesLabel(report.species);
    const title =
        report.animalName ??
        t("report.unnamed", { species, speciesLower: speciesLabelLower(report.species) });
    const subtitle = report.breed ? `${species} · ${report.breed}` : species;
    const authorName = authorDisplayName(report.author, t("common.deletedUser"));

    return (
        <Pressable
            onPress={onPress}
            accessibilityRole="link"
            accessibilityLabel={t(resolved ? "report.cardA11yResolved" : "report.cardA11y", {
                type: postTypeLabel(report.type),
                title,
            })}
            style={({ pressed }) => [styles.card, pressed && styles.pressed]}
        >
            <View style={styles.imageWrapper}>
                {report.mainImageUrl ? (
                    <Image
                        source={{ uri: report.mainImageUrl }}
                        style={styles.image}
                        contentFit="cover"
                        transition={150}
                        onError={onImageError}
                    />
                ) : (
                    <View style={[styles.image, styles.placeholder]}>
                        <Ionicons name="paw" size={34} color={colors.secondaryText} />
                    </View>
                )}
                {resolved && <View style={styles.resolvedOverlay} />}
            </View>

            <View style={styles.content}>
                <View style={styles.topRow}>
                    <StatusBadge type={report.type} resolved={resolved} />
                    <BookmarkButton saved={report.isSaved} onPress={onToggleSave} />
                </View>

                <Text style={styles.title} numberOfLines={1}>
                    {title}
                </Text>
                <Text style={styles.subtitle} numberOfLines={1}>
                    {subtitle}
                </Text>

                <Text style={styles.description} numberOfLines={2}>
                    {report.shortDescription}
                </Text>

                <View style={styles.metaRow}>
                    <Ionicons
                        name="location-outline"
                        size={14}
                        color={colors.secondaryText}
                    />
                    <Text style={styles.meta} numberOfLines={1}>
                        {report.locationDescription ?? t("report.locationUnspecified")}
                    </Text>
                </View>

                <View style={styles.footer}>
                    <Avatar
                        name={authorName}
                        imageUrl={report.author.profileImageUrl}
                        size={20}
                    />
                    <Text style={styles.author} numberOfLines={1}>
                        {authorName}
                    </Text>
                    {report.incidentAt && (
                        <Text style={styles.date}>{formatDate(report.incidentAt)}</Text>
                    )}
                </View>
            </View>
        </Pressable>
    );
}

const IMAGE_WIDTH = 112;

const styles = StyleSheet.create({
    card: {
        flexDirection: "row",
        backgroundColor: colors.surface,
        borderRadius: radius.lg,
        borderWidth: 1,
        borderColor: colors.border,
        overflow: "hidden",
        ...shadows.card,
    },
    pressed: {
        opacity: 0.92,
        transform: [{ scale: 0.99 }],
    },
    imageWrapper: {
        width: IMAGE_WIDTH,
        alignSelf: "stretch",
        backgroundColor: colors.muted,
    },
    image: {
        flex: 1,
        minHeight: 168,
    },
    placeholder: {
        alignItems: "center",
        justifyContent: "center",
    },
    resolvedOverlay: {
        ...StyleSheet.absoluteFill,
        backgroundColor: "rgba(245, 247, 244, 0.55)",
    },
    content: {
        flex: 1,
        paddingVertical: spacing.md,
        paddingLeft: spacing.md,
        paddingRight: spacing.sm,
    },
    topRow: {
        flexDirection: "row",
        alignItems: "center",
        justifyContent: "space-between",
        marginBottom: 2,
    },
    title: {
        ...typography.subheading,
        color: colors.text,
    },
    subtitle: {
        ...typography.caption,
        color: colors.secondaryText,
        marginBottom: spacing.xs + 2,
    },
    description: {
        ...typography.caption,
        color: colors.text,
        marginBottom: spacing.sm,
        paddingRight: spacing.xs,
    },
    metaRow: {
        flexDirection: "row",
        alignItems: "center",
        gap: 4,
        marginBottom: spacing.sm,
    },
    meta: {
        ...typography.caption,
        color: colors.secondaryText,
        flex: 1,
    },
    footer: {
        flexDirection: "row",
        alignItems: "center",
        gap: spacing.xs + 2,
        marginTop: "auto",
        paddingRight: spacing.xs,
    },
    author: {
        ...typography.caption,
        color: colors.secondaryText,
        flexShrink: 1,
        fontWeight: "500",
    },
    date: {
        ...typography.caption,
        color: colors.secondaryText,
        marginLeft: "auto",
    },
});
