import { useEffect, useState } from "react";
import {
    KeyboardAvoidingView,
    Platform,
    Pressable,
    ScrollView,
    StyleSheet,
    Text,
    View,
} from "react-native";
import { router, useLocalSearchParams } from "expo-router";
import { useTranslation } from "react-i18next";
import { useSafeAreaInsets } from "react-native-safe-area-context";

import { Button } from "../../components/Button";
import { ConfirmDialog } from "../../components/ConfirmDialog";
import { LoadingView } from "../../components/LoadingView";
import { PhotoPicker } from "../../components/PhotoPicker";
import { ReportFormFields } from "../../components/ReportFormFields";
import { ScreenHeader } from "../../components/ScreenHeader";
import { StepIndicator } from "../../components/StepIndicator";
import { colors, spacing, typography } from "../../constants/theme";
import { useIsDemoSession } from "../../context/AuthContext";
import { usePublishDraft } from "../../context/PublishDraftContext";
import { useToast } from "../../context/ToastContext";
import type { PostType } from "../../types/enums";
import {
    validateReport,
    validateReportForApi,
    type ReportFormErrors,
} from "../../utils/validation";

export default function ReportFormScreen() {
    const { t } = useTranslation();
    const insets = useSafeAreaInsets();
    const params = useLocalSearchParams<{ type?: string }>();
    const type: PostType = params.type === "Found" ? "Found" : "Lost";
    const isLost = type === "Lost";
    const accent = isLost ? colors.lost : colors.found;

    const { draft, beginDraft, updateDraft, analyze, discardDraft } = usePublishDraft();
    const { showToast } = useToast();
    const isDemo = useIsDemoSession();

    const [errors, setErrors] = useState<ReportFormErrors>({});
    const [discardOpen, setDiscardOpen] = useState(false);

    useEffect(() => {
        beginDraft(type);
    }, [type, beginDraft]);

    if (!draft || draft.type !== type) return <LoadingView />;

    function leaveKeepingDraft() {
        showToast(t("newReport.draftKept"), "info");
        router.back();
    }

    function handleContinue() {
        if (!draft) return;

        const found = isDemo
            ? validateReport(draft, type)
            : validateReportForApi(draft, type);
        setErrors(found);

        if (Object.keys(found).length > 0) {
            showToast(t("newReport.checkFields"), "error");
            return;
        }

        // Starts the AI analysis; the results screen shows its progress.
        analyze();
        router.push("/new-report/results");
    }

    return (
        <KeyboardAvoidingView
            style={styles.screen}
            behavior={Platform.OS === "ios" ? "padding" : undefined}
        >
            <ScreenHeader
                title={isLost ? t("publish.lostTitle") : t("publish.foundTitle")}
                onBack={leaveKeepingDraft}
                right={
                    <Pressable
                        onPress={() => setDiscardOpen(true)}
                        hitSlop={8}
                        accessibilityRole="button"
                    >
                        <Text style={styles.discard}>{t("newReport.discard")}</Text>
                    </Pressable>
                }
            />

            <ScrollView
                contentContainerStyle={styles.content}
                keyboardShouldPersistTaps="handled"
                showsVerticalScrollIndicator={false}
            >
                <StepIndicator step={1} label={t("newReport.stepDetails")} accent={accent} />

                <Text style={styles.intro}>
                    {isLost ? t("newReport.introLost") : t("newReport.introFound")}
                </Text>

                <PhotoPicker
                    photos={draft.photos}
                    onChange={(photos) => {
                        updateDraft({ photos });
                        setErrors((current) => {
                            if (!current.photos) return current;
                            const next = { ...current };
                            delete next.photos;
                            return next;
                        });
                    }}
                />
                {errors.photos && (
                    <Text style={styles.photoError}>
                        {t(`validation.${errors.photos}`)}
                    </Text>
                )}

                <ReportFormFields
                    type={type}
                    values={draft}
                    onChange={(patch) => {
                        updateDraft(patch);
                        // Clear the error of the field the user is fixing.
                        setErrors((current) => {
                            const next = { ...current };
                            if ("locationDescription" in patch) delete next.locationDescription;
                            if ("incidentAt" in patch) delete next.incidentAt;
                            if ("description" in patch) delete next.description;
                            if ("identifyingDetails" in patch || "color" in patch) {
                                delete next.identifyingDetails;
                            }
                            if ("latitude" in patch || "longitude" in patch) {
                                delete next.locationDescription;
                            }
                            return next;
                        });
                    }}
                    errors={errors}
                />
            </ScrollView>

            <View
                style={[
                    styles.footer,
                    { paddingBottom: Math.max(insets.bottom, spacing.md) },
                ]}
            >
                <Button
                    title={t("common.continue")}
                    icon="arrow-forward"
                    onPress={handleContinue}
                />
            </View>

            <ConfirmDialog
                visible={discardOpen}
                title={t("newReport.discardTitle")}
                message={t("newReport.discardMessage")}
                confirmLabel={t("newReport.discard")}
                cancelLabel={t("newReport.keepEditing")}
                destructive
                onCancel={() => setDiscardOpen(false)}
                onConfirm={() => {
                    setDiscardOpen(false);
                    discardDraft();
                    router.back();
                }}
            />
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
        marginTop: spacing.md,
        marginBottom: spacing.xl,
    },
    photoError: {
        ...typography.caption,
        color: colors.danger,
        marginTop: -spacing.md,
        marginBottom: spacing.lg,
    },
    discard: {
        ...typography.label,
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
