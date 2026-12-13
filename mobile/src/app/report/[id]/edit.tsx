import { useState } from "react";
import {
    KeyboardAvoidingView,
    Platform,
    ScrollView,
    StyleSheet,
    Text,
    View,
} from "react-native";
import { router, useLocalSearchParams } from "expo-router";
import { useTranslation } from "react-i18next";
import { useSafeAreaInsets } from "react-native-safe-area-context";

import { Button } from "../../../components/Button";
import { EmptyState } from "../../../components/EmptyState";
import { ReportFormFields } from "../../../components/ReportFormFields";
import { ScreenHeader } from "../../../components/ScreenHeader";
import { colors, spacing, typography } from "../../../constants/theme";
import { useReports } from "../../../context/ReportsContext";
import { useToast } from "../../../context/ToastContext";
import {
    validateReport,
    type ReportFormErrors,
    type ReportFormValues,
} from "../../../utils/validation";

export default function EditReportScreen() {
    const { t } = useTranslation();
    const insets = useSafeAreaInsets();
    const { id } = useLocalSearchParams<{ id: string }>();
    const { getPost, updatePost } = useReports();
    const { showToast } = useToast();

    const post = getPost(id);

    const [values, setValues] = useState<ReportFormValues | null>(() =>
        post
            ? {
                  species: post.species,
                  animalName: post.animalName ?? "",
                  breed: post.breed ?? "",
                  color: post.color ?? "",
                  identifyingDetails: post.identifyingDetails ?? "",
                  description: post.description ?? "",
                  locationDescription: post.locationDescription ?? "",
                  latitude: post.latitude,
                  longitude: post.longitude,
                  incidentAt: new Date(post.incidentAt ?? post.createdAt),
              }
            : null
    );
    const [errors, setErrors] = useState<ReportFormErrors>({});

    if (!post || !values || !post.isOwner) {
        return (
            <View style={styles.screen}>
                <ScreenHeader title={t("report.editReport")} />
                <EmptyState
                    icon="lock-closed-outline"
                    title={t("report.cantEditTitle")}
                    message={t("report.cantEditMessage")}
                    actionLabel={t("common.goBack")}
                    onAction={() => router.back()}
                />
            </View>
        );
    }

    const nonNull = (text: string) => text.trim() || null;

    function save() {
        const found = validateReport(values!, post!.type);
        setErrors(found);

        if (Object.keys(found).length > 0) {
            showToast(t("newReport.checkFields"), "error");
            return;
        }

        updatePost(post!.id, {
            animalName: nonNull(values!.animalName),
            species: values!.species,
            breed: nonNull(values!.breed),
            color: nonNull(values!.color),
            identifyingDetails: nonNull(values!.identifyingDetails),
            description: nonNull(values!.description),
            latitude: values!.latitude,
            longitude: values!.longitude,
            locationDescription: nonNull(values!.locationDescription),
            incidentAt: values!.incidentAt.toISOString(),
        });

        showToast(t("report.updatedToast"));
        router.back();
    }

    return (
        <KeyboardAvoidingView
            style={styles.screen}
            behavior={Platform.OS === "ios" ? "padding" : undefined}
        >
            <ScreenHeader title={t("report.editReport")} />

            <ScrollView
                contentContainerStyle={styles.content}
                keyboardShouldPersistTaps="handled"
                showsVerticalScrollIndicator={false}
            >
                <Text style={styles.intro}>
                    {post.type === "Lost" ? t("report.editIntroLost") : t("report.editIntroFound")}
                </Text>

                <ReportFormFields
                    type={post.type}
                    values={values}
                    errors={errors}
                    onChange={(patch) => setValues((current) => ({ ...current!, ...patch }))}
                />
            </ScrollView>

            <View
                style={[
                    styles.footer,
                    { paddingBottom: Math.max(insets.bottom, spacing.md) },
                ]}
            >
                <Button title={t("common.saveChanges")} icon="checkmark" onPress={save} />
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
    intro: {
        ...typography.body,
        color: colors.secondaryText,
        marginBottom: spacing.lg,
    },
    footer: {
        paddingHorizontal: spacing.lg,
        paddingTop: spacing.md,
        backgroundColor: colors.surface,
        borderTopWidth: 1,
        borderTopColor: colors.border,
    },
});
