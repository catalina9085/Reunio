import { StyleSheet, Text } from "react-native";
import { useTranslation } from "react-i18next";

import { colors, spacing, typography } from "../constants/theme";
import type { AnimalSpecies, PostType } from "../types/enums";
import {
    LIMITS,
    type ReportFormErrorCode,
    type ReportFormErrors,
    type ReportFormValues,
} from "../utils/validation";
import { DateTimeField } from "./DateTimeField";
import { ChoiceChips, FormField } from "./FormField";
import { LocationPicker } from "./LocationPicker";

type Props = {
    type: PostType;
    values: ReportFormValues;
    onChange: (patch: Partial<ReportFormValues>) => void;
    errors?: ReportFormErrors;
};

function mergeDate(base: Date, picked: Date, part: "date" | "time"): Date {
    const next = new Date(base);

    if (part === "date") {
        next.setFullYear(picked.getFullYear(), picked.getMonth(), picked.getDate());
    } else {
        next.setHours(picked.getHours(), picked.getMinutes(), 0, 0);
    }

    return next;
}

/** Shared by the two publish flows and by Edit Report. */
export function ReportFormFields({ type, values, onChange, errors = {} }: Props) {
    const { t } = useTranslation();
    const isLost = type === "Lost";

    const errorText = (code: ReportFormErrorCode | undefined) => {
        if (!code) return undefined;
        const max =
            code === "locationTooLong"
                ? LIMITS.locationDescription
                : code === "identifyingTooLong"
                  ? LIMITS.identifyingDetails
                  : LIMITS.description;
        return t(`validation.${code}`, { max });
    };

    const speciesOptions: { value: AnimalSpecies; label: string }[] = [
        { value: "Dog", label: t("enums.speciesShort.Dog") },
        { value: "Cat", label: t("enums.speciesShort.Cat") },
        { value: "Other", label: t("enums.speciesShort.Other") },
        ...(!isLost
            ? [{ value: "Unknown" as const, label: t("enums.speciesShort.Unknown") }]
            : []),
    ];

    return (
        <>
            <Text style={styles.section}>{t("form.aboutAnimal")}</Text>

            <ChoiceChips
                label={isLost ? t("form.species") : t("form.speciesIfKnown")}
                required={isLost}
                value={values.species}
                onChange={(species) => onChange({ species })}
                options={speciesOptions}
                hint={isLost ? undefined : t("form.speciesHint")}
            />

            {isLost && (
                <FormField
                    label={t("form.petName")}
                    value={values.animalName}
                    onChangeText={(animalName) => onChange({ animalName })}
                    placeholder={t("form.petNamePlaceholder")}
                    maxLength={LIMITS.name}
                />
            )}

            <FormField
                label={isLost ? t("form.breed") : t("form.breedIfKnown")}
                value={values.breed}
                onChangeText={(breed) => onChange({ breed })}
                placeholder={t("form.breedPlaceholder")}
                maxLength={LIMITS.name}
            />

            <FormField
                label={t("form.colour")}
                value={values.color}
                onChangeText={(color) => onChange({ color })}
                placeholder={t("form.colourPlaceholder")}
                maxLength={LIMITS.name}
            />

            <FormField
                label={t("form.identifying")}
                value={values.identifyingDetails}
                onChangeText={(identifyingDetails) => onChange({ identifyingDetails })}
                placeholder={t("form.identifyingPlaceholder")}
                multiline
                maxLength={LIMITS.identifyingDetails}
                error={errorText(errors.identifyingDetails)}
            />

            <Text style={styles.section}>
                {isLost ? t("form.whereWhenLost") : t("form.whereWhenFound")}
            </Text>

            <LocationPicker
                label={isLost ? t("form.locationLost") : t("form.locationFound")}
                required
                value={{
                    label: values.locationDescription,
                    latitude: values.latitude,
                    longitude: values.longitude,
                }}
                onChange={(location) =>
                    onChange({
                        locationDescription: location.label,
                        latitude: location.latitude,
                        longitude: location.longitude,
                    })
                }
                error={errorText(errors.locationDescription)}
            />

            <DateTimeField
                label={isLost ? t("form.dateLost") : t("form.dateFound")}
                mode="date"
                value={values.incidentAt}
                onChange={(picked) =>
                    onChange({ incidentAt: mergeDate(values.incidentAt, picked, "date") })
                }
            />

            <DateTimeField
                label={isLost ? t("form.timeLost") : t("form.timeFound")}
                mode="time"
                value={values.incidentAt}
                onChange={(picked) =>
                    onChange({ incidentAt: mergeDate(values.incidentAt, picked, "time") })
                }
                error={errorText(errors.incidentAt)}
            />

            <FormField
                label={t("form.description")}
                value={values.description}
                onChangeText={(description) => onChange({ description })}
                placeholder={
                    isLost
                        ? t("form.descriptionPlaceholderLost")
                        : t("form.descriptionPlaceholderFound")
                }
                multiline
                error={errorText(errors.description)}
            />
        </>
    );
}

const styles = StyleSheet.create({
    section: {
        ...typography.heading,
        color: colors.text,
        marginTop: spacing.md,
        marginBottom: spacing.md,
    },
});
