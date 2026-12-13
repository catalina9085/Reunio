import { createElement } from "react";
import { Platform, Pressable, StyleSheet, Text, View } from "react-native";
import { Ionicons } from "@expo/vector-icons";
import { useTranslation } from "react-i18next";
import DateTimePicker, {
    DateTimePickerAndroid,
    type DateTimePickerEvent,
} from "@react-native-community/datetimepicker";

import { colors, radius, spacing, typography } from "../constants/theme";
import { localeFor } from "../i18n";
import { FieldShell } from "./FormField";

type Props = {
    label: string;
    mode: "date" | "time";
    value: Date;
    onChange: (value: Date) => void;
    required?: boolean;
    error?: string | null;
};

function formatValue(value: Date, mode: "date" | "time", locale: string) {
    return mode === "date"
        ? value.toLocaleDateString(locale, {
              day: "numeric",
              month: "short",
              year: "numeric",
          })
        : value.toLocaleTimeString(locale, {
              hour: "2-digit",
              minute: "2-digit",
          });
}

function pad(value: number) {
    return String(value).padStart(2, "0");
}

export function DateTimeField({ label, mode, value, onChange, required, error }: Props) {
    const { i18n } = useTranslation();
    const locale = localeFor(i18n.resolvedLanguage ?? i18n.language);

    function handleChange(event: DateTimePickerEvent, selected?: Date) {
        if (event.type === "set" && selected) onChange(selected);
    }

    function openAndroidPicker() {
        DateTimePickerAndroid.open({
            value,
            mode,
            is24Hour: true,
            maximumDate: mode === "date" ? new Date() : undefined,
            onChange: handleChange,
        });
    }

    return (
        <FieldShell label={label} required={required} error={error}>
            {Platform.OS === "web" ? (
                // The native picker is unavailable on web; use a plain input.
                createElement("input", {
                    type: mode,
                    value:
                        mode === "date"
                            ? `${value.getFullYear()}-${pad(value.getMonth() + 1)}-${pad(value.getDate())}`
                            : `${pad(value.getHours())}:${pad(value.getMinutes())}`,
                    onChange: (event: { target: { value: string } }) => {
                        const next = new Date(value);
                        const text = event.target.value;
                        if (!text) return;

                        if (mode === "date") {
                            const [year, month, day] = text.split("-").map(Number);
                            next.setFullYear(year, month - 1, day);
                        } else {
                            const [hours, minutes] = text.split(":").map(Number);
                            next.setHours(hours, minutes);
                        }
                        onChange(next);
                    },
                    style: {
                        height: 50,
                        padding: "0 14px",
                        borderRadius: radius.md,
                        border: `1px solid ${colors.border}`,
                        fontSize: 15,
                    },
                })
            ) : Platform.OS === "ios" ? (
                <View style={styles.box}>
                    <Ionicons
                        name={mode === "date" ? "calendar-outline" : "time-outline"}
                        size={20}
                        color={colors.secondaryText}
                    />
                    <View style={styles.spacer} />
                    <DateTimePicker
                        value={value}
                        mode={mode}
                        display="compact"
                        locale={locale}
                        maximumDate={mode === "date" ? new Date() : undefined}
                        onChange={handleChange}
                        accentColor={colors.primary}
                    />
                </View>
            ) : (
                <Pressable
                    onPress={openAndroidPicker}
                    style={styles.box}
                    accessibilityRole="button"
                    accessibilityLabel={`${label}: ${formatValue(value, mode, locale)}`}
                >
                    <Ionicons
                        name={mode === "date" ? "calendar-outline" : "time-outline"}
                        size={20}
                        color={colors.secondaryText}
                    />
                    <Text style={styles.value}>{formatValue(value, mode, locale)}</Text>
                    <Ionicons
                        name="chevron-down"
                        size={18}
                        color={colors.secondaryText}
                    />
                </Pressable>
            )}
        </FieldShell>
    );
}

const styles = StyleSheet.create({
    box: {
        flexDirection: "row",
        alignItems: "center",
        gap: spacing.sm,
        minHeight: 50,
        paddingHorizontal: spacing.md + 2,
        backgroundColor: colors.surface,
        borderWidth: 1,
        borderColor: colors.border,
        borderRadius: radius.md,
    },
    spacer: {
        flex: 1,
    },
    value: {
        ...typography.body,
        flex: 1,
        color: colors.text,
    },
});
