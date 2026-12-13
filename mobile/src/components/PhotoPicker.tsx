import { Alert, Pressable, ScrollView, StyleSheet, Text, View } from "react-native";
import { Ionicons } from "@expo/vector-icons";
import { Image } from "expo-image";
import * as ImagePicker from "expo-image-picker";
import { useTranslation } from "react-i18next";

import { colors, radius, spacing, typography } from "../constants/theme";
import { FieldShell } from "./FormField";

type Props = {
    photos: string[];
    onChange: (photos: string[]) => void;
    maxPhotos?: number;
    label?: string;
    hint?: string;
};

export function PhotoPicker({
    photos,
    onChange,
    maxPhotos = 4,
    label,
    hint,
}: Props) {
    const { t } = useTranslation();
    const remaining = maxPhotos - photos.length;

    async function pickFromLibrary() {
        const result = await ImagePicker.launchImageLibraryAsync({
            mediaTypes: ["images"],
            allowsMultipleSelection: remaining > 1,
            selectionLimit: remaining,
            quality: 0.8,
        });

        if (!result.canceled) {
            onChange([...photos, ...result.assets.map((asset) => asset.uri)].slice(0, maxPhotos));
        }
    }

    async function takePhoto() {
        const permission = await ImagePicker.requestCameraPermissionsAsync();

        if (!permission.granted) {
            Alert.alert(t("photos.cameraTitle"), t("photos.cameraMessage"));
            return;
        }

        const result = await ImagePicker.launchCameraAsync({ quality: 0.8 });

        if (!result.canceled) {
            onChange([...photos, result.assets[0].uri].slice(0, maxPhotos));
        }
    }

    function addPhoto() {
        Alert.alert(t("photos.addTitle"), undefined, [
            { text: t("photos.takePhoto"), onPress: takePhoto },
            { text: t("photos.chooseFromLibrary"), onPress: pickFromLibrary },
            { text: t("common.cancel"), style: "cancel" },
        ]);
    }

    function removePhoto(uri: string) {
        onChange(photos.filter((photo) => photo !== uri));
    }

    return (
        <FieldShell label={label ?? t("photos.label")} hint={hint ?? t("photos.hint")}>
            <ScrollView
                horizontal
                showsHorizontalScrollIndicator={false}
                contentContainerStyle={styles.row}
            >
                {photos.map((uri, index) => (
                    <View key={uri} style={styles.thumbnailWrapper}>
                        <Image source={{ uri }} style={styles.thumbnail} contentFit="cover" />
                        {index === 0 && (
                            <View style={styles.mainTag}>
                                <Text style={styles.mainTagText}>{t("photos.main")}</Text>
                            </View>
                        )}
                        <Pressable
                            onPress={() => removePhoto(uri)}
                            style={styles.remove}
                            hitSlop={8}
                            accessibilityRole="button"
                            accessibilityLabel={t("photos.remove")}
                        >
                            <Ionicons name="close" size={14} color={colors.white} />
                        </Pressable>
                    </View>
                ))}

                {remaining > 0 && (
                    <Pressable
                        onPress={addPhoto}
                        style={({ pressed }) => [styles.add, pressed && { opacity: 0.7 }]}
                        accessibilityRole="button"
                        accessibilityLabel={t("photos.addTitle")}
                    >
                        <Ionicons name="camera-outline" size={26} color={colors.primary} />
                        <Text style={styles.addText}>
                            {photos.length === 0 ? t("photos.addPhoto") : t("photos.addMore")}
                        </Text>
                    </Pressable>
                )}
            </ScrollView>
        </FieldShell>
    );
}

const SIZE = 104;

const styles = StyleSheet.create({
    row: {
        gap: spacing.sm,
        paddingVertical: 2,
    },
    thumbnailWrapper: {
        width: SIZE,
        height: SIZE,
    },
    thumbnail: {
        width: SIZE,
        height: SIZE,
        borderRadius: radius.md,
        backgroundColor: colors.muted,
    },
    mainTag: {
        position: "absolute",
        left: 6,
        bottom: 6,
        backgroundColor: colors.overlay,
        paddingHorizontal: 6,
        paddingVertical: 2,
        borderRadius: 6,
    },
    mainTagText: {
        color: colors.white,
        fontSize: 10,
        fontWeight: "800",
        letterSpacing: 0.5,
    },
    remove: {
        position: "absolute",
        top: 6,
        right: 6,
        width: 22,
        height: 22,
        borderRadius: 11,
        alignItems: "center",
        justifyContent: "center",
        backgroundColor: colors.overlay,
    },
    add: {
        width: SIZE,
        height: SIZE,
        alignItems: "center",
        justifyContent: "center",
        gap: 4,
        borderRadius: radius.md,
        borderWidth: 1.5,
        borderStyle: "dashed",
        borderColor: colors.primary,
        backgroundColor: colors.primaryLight,
    },
    addText: {
        ...typography.caption,
        color: colors.primary,
        fontWeight: "700",
    },
});
