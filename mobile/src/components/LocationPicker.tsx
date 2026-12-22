import { useState } from "react";
import { ActivityIndicator, Pressable, StyleSheet, Text, TextInput, View } from "react-native";
import { Ionicons } from "@expo/vector-icons";
import { useTranslation } from "react-i18next";

import { colors, radius, spacing, typography } from "../constants/theme";
import {
    geocodeAddress,
    getCurrentCoordinates,
    reverseGeocodeLabel,
    type Coordinates,
} from "../utils/location";
import { FieldShell } from "./FormField";
import { MapPickerModal } from "./MapPickerModal";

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

export function LocationPicker({ label, value, onChange, error, required }: Props) {
    const { t } = useTranslation();
    const [mapOpen, setMapOpen] = useState(false);
    const [busy, setBusy] = useState(false);
    const [notFound, setNotFound] = useState(false);

    const hasCoordinates = value.latitude !== null && value.longitude !== null;
    const coordinates: Coordinates | null = hasCoordinates
        ? { latitude: value.latitude!, longitude: value.longitude! }
        : null;

    async function searchAddress() {
        const query = value.label.trim();
        if (!query) return;

        setBusy(true);
        setNotFound(false);

        const result = await geocodeAddress(query);

        if (result) onChange({ label: value.label, ...result });
        else setNotFound(true);

        setBusy(false);
    }

    async function useMyLocation() {
        setBusy(true);
        setNotFound(false);

        const result = await getCurrentCoordinates();

        if (result) {
            const name = await reverseGeocodeLabel(result);
            onChange({ label: name ?? t("location.currentLocation"), ...result });
        }

        setBusy(false);
    }

    async function confirmMapLocation(result: Coordinates) {
        setMapOpen(false);
        setNotFound(false);
        setBusy(true);

        const name = await reverseGeocodeLabel(result);
        onChange({ label: name ?? value.label ?? t("location.selectedLocation"), ...result });

        setBusy(false);
    }

    return (
        <FieldShell
            label={label}
            required={required}
            error={error ?? (notFound ? t("location.notFound") : null)}
            hint={t("location.searchHint")}
        >
            <View style={[styles.inputBox, !!error && styles.inputError]}>
                <Ionicons name="search" size={19} color={colors.secondaryText} />
                <TextInput
                    style={styles.input}
                    value={value.label}
                    onChangeText={(text) => {
                        setNotFound(false);
                        // Typing a new address invalidates the previous pin.
                        onChange({ label: text, latitude: null, longitude: null });
                    }}
                    onSubmitEditing={searchAddress}
                    returnKeyType="search"
                    placeholder={t("location.placeholder")}
                    placeholderTextColor={colors.secondaryText}
                    accessibilityLabel={label}
                    maxLength={200}
                />
                {busy && <ActivityIndicator size="small" color={colors.primary} />}
            </View>

            <View style={styles.actions}>
                <Pressable
                    style={styles.action}
                    onPress={() => setMapOpen(true)}
                    accessibilityRole="button"
                >
                    <Ionicons name="map-outline" size={18} color={colors.primary} />
                    <Text style={styles.actionText}>{t("location.pickOnMap")}</Text>
                </Pressable>
                <Pressable
                    style={styles.action}
                    onPress={useMyLocation}
                    accessibilityRole="button"
                >
                    <Ionicons name="locate-outline" size={18} color={colors.primary} />
                    <Text style={styles.actionText}>{t("location.useMyLocation")}</Text>
                </Pressable>
            </View>

            {hasCoordinates && (
                <View style={styles.pinned}>
                    <Ionicons name="checkmark-circle" size={18} color={colors.primary} />
                    <Text style={styles.pinnedText}>{t("location.pinPlaced")}</Text>
                </View>
            )}

            <MapPickerModal
                visible={mapOpen}
                initial={coordinates}
                title={label}
                onCancel={() => setMapOpen(false)}
                onConfirm={confirmMapLocation}
            />
        </FieldShell>
    );
}

const styles = StyleSheet.create({
    inputBox: {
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
    inputError: {
        borderColor: colors.danger,
        backgroundColor: colors.dangerLight,
    },
    input: {
        ...typography.body,
        flex: 1,
        color: colors.text,
        paddingVertical: spacing.md,
    },
    actions: {
        flexDirection: "row",
        gap: spacing.sm,
        marginTop: spacing.sm,
    },
    action: {
        flex: 1,
        flexDirection: "row",
        alignItems: "center",
        justifyContent: "center",
        gap: 6,
        minHeight: 44,
        borderRadius: radius.md,
        backgroundColor: colors.primaryLight,
    },
    actionText: {
        ...typography.label,
        color: colors.primary,
    },
    pinned: {
        flexDirection: "row",
        alignItems: "center",
        gap: 6,
        marginTop: spacing.sm,
    },
    pinnedText: {
        ...typography.caption,
        color: colors.primary,
        fontWeight: "600",
    },
});
