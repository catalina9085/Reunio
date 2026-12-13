import { Alert } from "react-native";
import * as Location from "expo-location";

import i18n from "../i18n";

export interface Coordinates {
    latitude: number;
    longitude: number;
}

/** Asks for permission (once) and returns the device position, or null. */
export async function getCurrentCoordinates(): Promise<Coordinates | null> {
    const permission = await Location.requestForegroundPermissionsAsync();

    if (!permission.granted) {
        Alert.alert(
            i18n.t("location.permissionTitle"),
            i18n.t("location.permissionMessage")
        );
        return null;
    }

    try {
        const position = await Location.getCurrentPositionAsync({
            accuracy: Location.Accuracy.Balanced,
        });

        return {
            latitude: position.coords.latitude,
            longitude: position.coords.longitude,
        };
    } catch {
        Alert.alert(
            i18n.t("location.unavailableTitle"),
            i18n.t("location.unavailableMessage")
        );
        return null;
    }
}

export async function geocodeAddress(address: string): Promise<Coordinates | null> {
    try {
        const [result] = await Location.geocodeAsync(address);
        return result
            ? { latitude: result.latitude, longitude: result.longitude }
            : null;
    } catch {
        return null;
    }
}

export async function reverseGeocodeLabel(
    coordinates: Coordinates
): Promise<string | null> {
    try {
        const [place] = await Location.reverseGeocodeAsync(coordinates);
        if (!place) return null;

        const street = [place.street ?? place.name, place.streetNumber]
            .filter(Boolean)
            .join(" ");

        const label = [street || place.district, place.city ?? place.subregion]
            .filter(Boolean)
            .join(", ");

        return label || null;
    } catch {
        return null;
    }
}
