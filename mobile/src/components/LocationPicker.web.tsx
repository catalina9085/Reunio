import { StyleSheet, TextInput } from "react-native";
import { useTranslation } from "react-i18next";

import { colors, radius, spacing, typography } from "../constants/theme";
import { FieldShell } from "./FormField";

export interface PickedLocation {
    label: string;
    latitude: number | null;
    longitude: number | null;
}

type Props = {
    label: string;
    value: PickedLocation;
    onChange: (value: PickedLocation) => void;
    error?: string | null;
    required?: boolean;
};

/** Web preview: maps and device location are only available in the native app. */
export function LocationPicker({ label, value, onChange, error, required }: Props) {
    const { t } = useTranslation();

    return (
        <FieldShell
            label={label}
            required={required}
            error={error}
            hint={t("location.webHint")}
        >
            <TextInput
                style={styles.input}
                value={value.label}
                onChangeText={(text) =>
                    onChange({ label: text, latitude: 45.7489, longitude: 21.2087 })
                }
                placeholder={t("location.placeholder")}
                placeholderTextColor={colors.secondaryText}
                maxLength={200}
            />
        </FieldShell>
    );
}

const styles = StyleSheet.create({
    input: {
        ...typography.body,
        minHeight: 50,
        paddingHorizontal: spacing.md + 2,
        color: colors.text,
        backgroundColor: colors.surface,
        borderWidth: 1,
        borderColor: colors.border,
        borderRadius: radius.md,
    },
});
