import { useState } from "react";
import { Modal, StyleSheet, Text, View } from "react-native";
import { Ionicons } from "@expo/vector-icons";
import { useTranslation } from "react-i18next";
import MapView, { type Region } from "react-native-maps";
import { useSafeAreaInsets } from "react-native-safe-area-context";

import { colors, radius, shadows, spacing, typography } from "../constants/theme";
import { ROMANIA_REGION } from "../utils/geo";
import type { Coordinates } from "../utils/location";
import { Button } from "./Button";
import { ScreenHeader } from "./ScreenHeader";

type Props = {
    visible: boolean;
    initial: Coordinates | null;
    title: string;
    onCancel: () => void;
    onConfirm: (coordinates: Coordinates) => void;
};

/** Full-screen map with a fixed pin in the centre: move the map to choose a spot. */
export function MapPickerModal({ visible, initial, title, onCancel, onConfirm }: Props) {
    const { t } = useTranslation();
    const insets = useSafeAreaInsets();

    const initialRegion: Region = initial
        ? { ...initial, latitudeDelta: 0.02, longitudeDelta: 0.02 }
        : ROMANIA_REGION;

    const [center, setCenter] = useState<Coordinates>(
        initial ?? { latitude: ROMANIA_REGION.latitude, longitude: ROMANIA_REGION.longitude }
    );

    return (
        <Modal
            visible={visible}
            animationType="slide"
            onRequestClose={onCancel}
            presentationStyle="fullScreen"
        >
            <View style={styles.root}>
                <ScreenHeader title={title} icon="close" onBack={onCancel} />

                <View style={styles.mapWrapper}>
                    <MapView
                        style={StyleSheet.absoluteFill}
                        initialRegion={initialRegion}
                        onRegionChangeComplete={(region) =>
                            setCenter({
                                latitude: region.latitude,
                                longitude: region.longitude,
                            })
                        }
                    />

                    <View pointerEvents="none" style={styles.pinWrapper}>
                        <Ionicons name="location-sharp" size={44} color={colors.lost} />
                    </View>

                    <View
                        style={[
                            styles.footer,
                            { paddingBottom: Math.max(insets.bottom, spacing.lg) },
                        ]}
                    >
                        <Text style={styles.hint}>{t("location.mapHint")}</Text>
                        <Button
                            title={t("location.useThisLocation")}
                            icon="checkmark"
                            onPress={() => onConfirm(center)}
                        />
                    </View>
                </View>
            </View>
        </Modal>
    );
}

const styles = StyleSheet.create({
    root: {
        flex: 1,
        backgroundColor: colors.background,
    },
    mapWrapper: {
        flex: 1,
    },
    pinWrapper: {
        ...StyleSheet.absoluteFill,
        alignItems: "center",
        justifyContent: "center",
        // The pin tip, not its centre, marks the position.
        paddingBottom: 44,
    },
    footer: {
        position: "absolute",
        left: 0,
        right: 0,
        bottom: 0,
        gap: spacing.md,
        padding: spacing.lg,
        backgroundColor: colors.surface,
        borderTopLeftRadius: radius.lg,
        borderTopRightRadius: radius.lg,
        ...shadows.raised,
    },
    hint: {
        ...typography.caption,
        color: colors.secondaryText,
        textAlign: "center",
    },
});
