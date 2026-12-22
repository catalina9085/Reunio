import { useState } from "react";
import { StyleSheet, Text, TextInput, View } from "react-native";
import { useTranslation } from "react-i18next";

import { colors, radius, spacing, typography } from "../constants/theme";
import type { AnimalSpecies, DatePeriod } from "../types/enums";
import {
    EMPTY_ADVANCED_FILTERS,
    type AdvancedFilters,
} from "../utils/filters";
import { BottomSheet } from "./BottomSheet";
import { Button } from "./Button";
import { FilterChip } from "./FilterChip";

type Props = {
    visible: boolean;
    value: AdvancedFilters;
    onApply: (filters: AdvancedFilters) => void;
    onClose: () => void;
    /** The map has its own location search, so it hides the location field. */
    showLocation?: boolean;
};

const PERIODS: DatePeriod[] = ["Today", "Last7Days", "Last30Days"];

const SPECIES: AnimalSpecies[] = ["Dog", "Cat", "Other", "Unknown"];

export function FiltersSheet({
    visible,
    value,
    onApply,
    onClose,
    showLocation = true,
}: Props) {
    const { t } = useTranslation();
    const [draft, setDraft] = useState(value);

    // Start from the applied filters every time the sheet opens.
    const [wasVisible, setWasVisible] = useState(visible);
    if (visible !== wasVisible) {
        setWasVisible(visible);
        if (visible) setDraft(value);
    }

    return (
        <BottomSheet visible={visible} onClose={onClose} title={t("filters.title")}>
            <Text style={styles.sectionTitle}>{t("filters.date")}</Text>
            <View style={styles.row}>
                {PERIODS.map((period) => (
                    <FilterChip
                        key={period}
                        label={t(`enums.datePeriod.${period}`)}
                        selected={draft.period === period}
                        onPress={() =>
                            setDraft((current) => ({
                                ...current,
                                period: current.period === period ? null : period,
                            }))
                        }
                    />
                ))}
            </View>

            <Text style={styles.sectionTitle}>{t("filters.species")}</Text>
            <View style={styles.row}>
                {SPECIES.map((species) => (
                    <FilterChip
                        key={species}
                        label={t(`enums.speciesShort.${species}`)}
                        selected={draft.species === species}
                        onPress={() =>
                            setDraft((current) => ({
                                ...current,
                                species: current.species === species ? null : species,
                            }))
                        }
                    />
                ))}
            </View>

            {showLocation && (
                <>
                    <Text style={styles.sectionTitle}>{t("filters.location")}</Text>
                    <TextInput
                        style={styles.input}
                        value={draft.location}
                        onChangeText={(location) =>
                            setDraft((current) => ({ ...current, location }))
                        }
                        placeholder={t("filters.locationPlaceholder")}
                        placeholderTextColor={colors.secondaryText}
                        accessibilityLabel={t("filters.location")}
                    />
                </>
            )}

            <View style={styles.actions}>
                <Button
                    title={t("filters.clear")}
                    variant="secondary"
                    onPress={() => setDraft(EMPTY_ADVANCED_FILTERS)}
                    style={styles.action}
                />
                <Button
                    title={t("filters.apply")}
                    onPress={() => {
                        onApply(draft);
                        onClose();
                    }}
                    style={styles.action}
                />
            </View>
        </BottomSheet>
    );
}

const styles = StyleSheet.create({
    sectionTitle: {
        ...typography.label,
        color: colors.secondaryText,
        marginBottom: spacing.sm,
        marginTop: spacing.sm,
        textTransform: "uppercase",
        letterSpacing: 0.6,
    },
    row: {
        flexDirection: "row",
        flexWrap: "wrap",
        gap: spacing.sm,
        marginBottom: spacing.md,
    },
    input: {
        ...typography.body,
        minHeight: 50,
        paddingHorizontal: spacing.md + 2,
        color: colors.text,
        backgroundColor: colors.background,
        borderWidth: 1,
        borderColor: colors.border,
        borderRadius: radius.md,
    },
    actions: {
        flexDirection: "row",
        gap: spacing.md,
        marginTop: spacing.xl,
    },
    action: {
        flex: 1,
    },
});
