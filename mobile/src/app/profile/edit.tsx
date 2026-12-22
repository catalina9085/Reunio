import { useState } from "react";
import {
    KeyboardAvoidingView,
    Platform,
    Pressable,
    ScrollView,
    StyleSheet,
    Text,
    View,
} from "react-native";
import { router } from "expo-router";
import * as ImagePicker from "expo-image-picker";
import { useTranslation } from "react-i18next";
import { useSafeAreaInsets } from "react-native-safe-area-context";

import { Avatar } from "../../components/Avatar";
import { Button } from "../../components/Button";
import { FormField } from "../../components/FormField";
import { ScreenHeader } from "../../components/ScreenHeader";
import { colors, spacing, typography } from "../../constants/theme";
import { useAuth } from "../../context/AuthContext";
import { useToast } from "../../context/ToastContext";

export default function EditProfileScreen() {
    const { t } = useTranslation();
    const insets = useSafeAreaInsets();
    const { user, updateProfile } = useAuth();
    const { showToast } = useToast();

    const [displayName, setDisplayName] = useState(user?.displayName ?? "");
    const [photo, setPhoto] = useState(user?.profileImageUrl ?? null);
    const [nameError, setNameError] = useState(false);

    if (!user) return null;

    async function pickPhoto() {
        const result = await ImagePicker.launchImageLibraryAsync({
            mediaTypes: ["images"],
            allowsEditing: true,
            aspect: [1, 1],
            quality: 0.8,
        });

        if (!result.canceled) setPhoto(result.assets[0].uri);
    }

    function save() {
        const name = displayName.trim();

        if (name.length < 2) {
            setNameError(true);
            return;
        }

        updateProfile({ displayName: name, profileImageUrl: photo });
        showToast(t("account.profileUpdated"));
        router.back();
    }

    return (
        <KeyboardAvoidingView
            style={styles.screen}
            behavior={Platform.OS === "ios" ? "padding" : undefined}
        >
            <ScreenHeader title={t("account.editProfile")} />

            <ScrollView
                contentContainerStyle={styles.content}
                keyboardShouldPersistTaps="handled"
            >
                <View style={styles.avatarBlock}>
                    <Avatar name={displayName || user.displayName} imageUrl={photo} size={96} />
                    <Pressable onPress={pickPhoto} accessibilityRole="button">
                        <Text style={styles.changePhoto}>{t("account.changePhoto")}</Text>
                    </Pressable>
                    {photo && (
                        <Pressable onPress={() => setPhoto(null)} accessibilityRole="button">
                            <Text style={styles.removePhoto}>{t("photos.remove")}</Text>
                        </Pressable>
                    )}
                </View>

                <FormField
                    label={t("account.displayName")}
                    required
                    value={displayName}
                    onChangeText={(text) => {
                        setDisplayName(text);
                        setNameError(false);
                    }}
                    maxLength={60}
                    error={nameError ? t("validation.nameTooShort") : null}
                    hint={t("account.displayNameHint")}
                />

                <FormField
                    label={t("account.email")}
                    value={user.email ?? ""}
                    editable={false}
                    hint={t("account.emailHint")}
                />
            </ScrollView>

            <View
                style={[
                    styles.footer,
                    { paddingBottom: Math.max(insets.bottom, spacing.md) },
                ]}
            >
                <Button title={t("common.saveChanges")} onPress={save} />
            </View>
        </KeyboardAvoidingView>
    );
}

const styles = StyleSheet.create({
    screen: {
        flex: 1,
        backgroundColor: colors.background,
    },
    content: {
        paddingHorizontal: spacing.lg,
        paddingBottom: spacing.xxl,
    },
    avatarBlock: {
        alignItems: "center",
        gap: spacing.sm,
        paddingVertical: spacing.xl,
    },
    changePhoto: {
        ...typography.label,
        color: colors.primary,
    },
    removePhoto: {
        ...typography.caption,
        color: colors.danger,
    },
    footer: {
        paddingHorizontal: spacing.lg,
        paddingTop: spacing.md,
        backgroundColor: colors.surface,
        borderTopWidth: 1,
        borderTopColor: colors.border,
    },
});
