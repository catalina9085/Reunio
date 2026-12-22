import { useEffect, useRef, useState } from "react";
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
import { useAuth, useIsDemoSession } from "../../context/AuthContext";
import { useToast } from "../../context/ToastContext";
import { usersService } from "../../services/users.service";
import { errorMessage } from "../../utils/cursor";
import { isRemoteImageUrl, isUserProfile } from "../../utils/profile";
import { buildProfileFormData } from "../../utils/profileForm";
import { LIMITS } from "../../utils/validation";

interface PickedPhoto {
    uri: string;
    mimeType: string | null;
    fileName: string | null;
    fileSize: number | null;
}

export default function EditProfileScreen() {
    const { t } = useTranslation();
    const insets = useSafeAreaInsets();
    const { user, updateProfile, applyProfile, refreshProfile } = useAuth();
    const isDemo = useIsDemoSession();
    const { showToast } = useToast();

    const [displayName, setDisplayName] = useState(user?.displayName ?? "");
    const [photo, setPhoto] = useState(user?.profileImageUrl ?? null);
    const [pickedPhoto, setPickedPhoto] = useState<PickedPhoto | null>(null);
    const [photoRemoved, setPhotoRemoved] = useState(false);
    const [nameError, setNameError] = useState<string | null>(null);
    const [saveError, setSaveError] = useState<string | null>(null);
    const [saving, setSaving] = useState(false);

    const saveLock = useRef(false);
    const imageReloadTried = useRef(false);
    const photoDirty = useRef(false);

    const nameMax = isDemo ? LIMITS.name : LIMITS.displayName;

    useEffect(() => {
        if (!user || photoDirty.current) return;
        setPhoto(user.profileImageUrl);
        setPickedPhoto(null);
        setPhotoRemoved(false);
        imageReloadTried.current = false;
    }, [user, user?.profileImageUrl]);

    if (!user) return null;

    async function pickPhoto() {
        if (saving) return;

        const result = await ImagePicker.launchImageLibraryAsync({
            mediaTypes: ["images"],
            allowsEditing: true,
            aspect: [1, 1],
            quality: 0.8,
        });

        if (result.canceled) return;

        const asset = result.assets[0];
        if (!asset?.uri) return;

        if (
            !isDemo &&
            typeof asset.fileSize === "number" &&
            asset.fileSize > LIMITS.profilePhotoBytes
        ) {
            setSaveError(t("account.photoTooLarge"));
            return;
        }

        photoDirty.current = true;
        setPickedPhoto({
            uri: asset.uri,
            mimeType: asset.mimeType ?? null,
            fileName: asset.fileName ?? null,
            fileSize: asset.fileSize ?? null,
        });
        setPhoto(asset.uri);
        setPhotoRemoved(false);
        setSaveError(null);
    }

    function removePhoto() {
        if (saving) return;
        photoDirty.current = true;
        setPickedPhoto(null);
        setPhoto(null);
        setPhotoRemoved(true);
        setSaveError(null);
    }

    function validateName(name: string): string | null {
        if (name.length < LIMITS.displayNameMin) {
            return t("validation.nameTooShort");
        }
        if (name.length > nameMax) {
            return t("validation.nameTooLong", { max: nameMax });
        }
        return null;
    }

    async function saveDemo(name: string) {
        updateProfile({ displayName: name, profileImageUrl: photo });
        showToast(t("account.profileUpdated"));
        router.back();
    }

    async function saveReal(name: string) {
        const currentUser = user;
        if (!currentUser) return;

        const form = await buildProfileFormData({
            displayName: name,
            photoUri: pickedPhoto?.uri ?? null,
            photoMimeType: pickedPhoto?.mimeType,
            photoFileName: pickedPhoto?.fileName,
            removeProfileImage:
                photoRemoved && !pickedPhoto && !!currentUser.profileImageUrl,
        });

        const profile = await usersService.updateProfile(form);
        if (!isUserProfile(profile) || profile.id !== currentUser.id) {
            throw new Error(t("errors.profileSaveFailed"));
        }

        applyProfile(profile);
        showToast(t("account.profileUpdated"));
        router.back();
    }

    async function save() {
        if (saveLock.current || saving) return;

        const name = displayName.trim();
        const validationError = validateName(name);
        if (validationError) {
            setNameError(validationError);
            return;
        }

        saveLock.current = true;
        setSaving(true);
        setSaveError(null);

        try {
            if (isDemo) {
                await saveDemo(name);
            } else {
                await saveReal(name);
            }
        } catch (caught) {
            const message = errorMessage(caught, t("errors.profileSaveFailed"));
            setSaveError(message);
            showToast(message, "error");
        } finally {
            saveLock.current = false;
            setSaving(false);
        }
    }

    function onAvatarError() {
        if (isDemo || photoDirty.current || imageReloadTried.current) return;
        if (!isRemoteImageUrl(photo)) return;
        imageReloadTried.current = true;
        void refreshProfile();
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
                    <Avatar
                        name={displayName || user.displayName}
                        imageUrl={photo}
                        size={96}
                        onError={onAvatarError}
                    />
                    <Pressable
                        onPress={() => void pickPhoto()}
                        accessibilityRole="button"
                        disabled={saving}
                    >
                        <Text style={styles.changePhoto}>{t("account.changePhoto")}</Text>
                    </Pressable>
                    {photo && (
                        <Pressable
                            onPress={removePhoto}
                            accessibilityRole="button"
                            disabled={saving}
                        >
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
                        setNameError(null);
                    }}
                    maxLength={nameMax}
                    error={nameError}
                    hint={
                        isDemo
                            ? t("account.displayNameHint")
                            : t("account.displayNameHintApi", {
                                  min: LIMITS.displayNameMin,
                                  max: LIMITS.displayName,
                              })
                    }
                    editable={!saving}
                />

                {user.email ? (
                    <FormField
                        label={t("account.email")}
                        value={user.email}
                        editable={false}
                        hint={t("account.emailHint")}
                    />
                ) : null}

                {saveError ? (
                    <Text style={styles.saveError} accessibilityLiveRegion="polite">
                        {saveError}
                    </Text>
                ) : null}
            </ScrollView>

            <View
                style={[
                    styles.footer,
                    { paddingBottom: Math.max(insets.bottom, spacing.md) },
                ]}
            >
                <Button
                    title={saving ? t("account.savingProfile") : t("common.saveChanges")}
                    onPress={() => void save()}
                    loading={saving}
                    disabled={saving}
                />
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
    saveError: {
        ...typography.caption,
        color: colors.danger,
        fontWeight: "600",
        marginBottom: spacing.md,
    },
    footer: {
        paddingHorizontal: spacing.lg,
        paddingTop: spacing.md,
        backgroundColor: colors.surface,
        borderTopWidth: 1,
        borderTopColor: colors.border,
    },
});
