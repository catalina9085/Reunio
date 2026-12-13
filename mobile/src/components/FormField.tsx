import type { ReactNode } from "react";
import {
    Pressable,
    StyleSheet,
    Text,
    TextInput,
    View,
    type TextInputProps,
} from "react-native";
import { useTranslation } from "react-i18next";

import { colors, radius, spacing, typography } from "../constants/theme";

type FieldShellProps = {
    label: string;
    required?: boolean;
    hint?: string;
    error?: string | null;
    children: ReactNode;
};

/** Label, required/optional marker, hint and error text around any input. */
export function FieldShell({ label, required, hint, error, children }: FieldShellProps) {
    const { t } = useTranslation();

    return (
        <View style={styles.field}>
            <View style={styles.labelRow}>
                <Text style={styles.label}>{label}</Text>
                <Text style={[styles.marker, required && styles.markerRequired]}>
                    {required ? t("common.required") : t("common.optional")}
                </Text>
            </View>
            {children}
            {error ? (
                <Text style={styles.error} accessibilityLiveRegion="polite">
                    {error}
                </Text>
            ) : (
                hint && <Text style={styles.hint}>{hint}</Text>
            )}
        </View>
    );
}

type FormFieldProps = Omit<FieldShellProps, "children"> &
    Pick<
        TextInputProps,
        | "value"
        | "onChangeText"
        | "placeholder"
        | "multiline"
        | "keyboardType"
        | "autoCapitalize"
        | "maxLength"
        | "editable"
    >;

export function FormField({
    label,
    required,
    hint,
    error,
    multiline,
    ...inputProps
}: FormFieldProps) {
    return (
        <FieldShell label={label} required={required} hint={hint} error={error}>
            <TextInput
                {...inputProps}
                multiline={multiline}
                placeholderTextColor={colors.secondaryText}
                textAlignVertical={multiline ? "top" : "center"}
                accessibilityLabel={label}
                style={[
                    styles.input,
                    multiline && styles.multiline,
                    !!error && styles.inputError,
                    inputProps.editable === false && styles.inputDisabled,
                ]}
            />
        </FieldShell>
    );
}

type ChoiceChipsProps<T extends string> = {
    label: string;
    required?: boolean;
    options: { value: T; label: string }[];
    value: T;
    onChange: (value: T) => void;
    hint?: string;
};

export function ChoiceChips<T extends string>({
    label,
    required,
    options,
    value,
    onChange,
    hint,
}: ChoiceChipsProps<T>) {
    return (
        <FieldShell label={label} required={required} hint={hint}>
            <View style={styles.choiceRow}>
                {options.map((option) => {
                    const selected = option.value === value;

                    return (
                        <Pressable
                            key={option.value}
                            onPress={() => onChange(option.value)}
                            accessibilityRole="radio"
                            accessibilityState={{ selected }}
                            style={[styles.choice, selected && styles.choiceSelected]}
                        >
                            <Text
                                style={[
                                    styles.choiceText,
                                    selected && styles.choiceTextSelected,
                                ]}
                            >
                                {option.label}
                            </Text>
                        </Pressable>
                    );
                })}
            </View>
        </FieldShell>
    );
}

const styles = StyleSheet.create({
    field: {
        marginBottom: spacing.lg,
    },
    labelRow: {
        flexDirection: "row",
        alignItems: "baseline",
        justifyContent: "space-between",
        marginBottom: spacing.sm - 1,
    },
    label: {
        ...typography.label,
        color: colors.text,
    },
    marker: {
        ...typography.caption,
        color: colors.secondaryText,
    },
    markerRequired: {
        color: colors.primary,
        fontWeight: "700",
    },
    input: {
        ...typography.body,
        minHeight: 50,
        paddingHorizontal: spacing.md + 2,
        paddingVertical: spacing.md,
        color: colors.text,
        backgroundColor: colors.surface,
        borderWidth: 1,
        borderColor: colors.border,
        borderRadius: radius.md,
    },
    multiline: {
        minHeight: 104,
        paddingTop: spacing.md,
    },
    inputError: {
        borderColor: colors.danger,
        backgroundColor: colors.dangerLight,
    },
    inputDisabled: {
        backgroundColor: colors.muted,
        color: colors.secondaryText,
    },
    hint: {
        ...typography.caption,
        color: colors.secondaryText,
        marginTop: spacing.xs + 2,
    },
    error: {
        ...typography.caption,
        color: colors.danger,
        marginTop: spacing.xs + 2,
        fontWeight: "600",
    },
    choiceRow: {
        flexDirection: "row",
        flexWrap: "wrap",
        gap: spacing.sm,
    },
    choice: {
        minHeight: 44,
        paddingHorizontal: spacing.lg,
        alignItems: "center",
        justifyContent: "center",
        backgroundColor: colors.surface,
        borderWidth: 1,
        borderColor: colors.border,
        borderRadius: radius.md,
    },
    choiceSelected: {
        backgroundColor: colors.primaryLight,
        borderColor: colors.primary,
    },
    choiceText: {
        ...typography.label,
        color: colors.text,
    },
    choiceTextSelected: {
        color: colors.primary,
        fontWeight: "700",
    },
});
