import { useEffect, useRef, useState } from "react";
import {
    KeyboardAvoidingView,
    Platform,
    ScrollView,
    StyleSheet,
    Switch,
    Text,
    View,
} from "react-native";
import { router, useLocalSearchParams } from "expo-router";
import { useTranslation } from "react-i18next";
import { useSafeAreaInsets } from "react-native-safe-area-context";

import { Button } from "../../../components/Button";
import { EmptyState, ErrorState } from "../../../components/EmptyState";
import { LoadingView } from "../../../components/LoadingView";
import { ReportFormFields } from "../../../components/ReportFormFields";
import { ScreenHeader } from "../../../components/ScreenHeader";
import { colors, spacing, typography } from "../../../constants/theme";
import { useAuth, useIsDemoSession } from "../../../context/AuthContext";
import { patchFromDetails, usePostSync } from "../../../context/PostSyncContext";
import { useReports } from "../../../context/ReportsContext";
import { useToast } from "../../../context/ToastContext";
import { usePostDetails } from "../../../hooks/usePostDetails";
import { ApiError } from "../../../services/api";
import { postsService } from "../../../services/posts.service";
import type { PostType } from "../../../types/enums";
import type { UpdatePostRequest } from "../../../types/posts";
import { errorMessage } from "../../../utils/cursor";
import { mergeIdentifyingDetails } from "../../../utils/publishForm";
import {
    validateReport,
    validateReportForApiEdit,
    type ReportFormErrors,
    type ReportFormValues,
} from "../../../utils/validation";

function routeId(value: string | string[] | undefined): string | undefined {
    if (Array.isArray(value)) return value[0];
    return value;
}

const nonNull = (text: string) => text.trim() || null;

function formValuesFromPost(post: {
    species: ReportFormValues["species"];
    animalName: string | null;
    breed: string | null;
    color?: string | null;
    identifyingDetails: string | null;
    description: string | null;
    locationDescription: string | null;
    latitude: number | null;
    longitude: number | null;
    incidentAt: string | null;
    createdAt: string;
}): ReportFormValues {
    return {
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
    };
}

export default function EditReportScreen() {
    const isDemo = useIsDemoSession();
    return isDemo ? <DemoEditReportScreen /> : <ApiEditReportScreen />;
}

function DemoEditReportScreen() {
    const { t } = useTranslation();
    const insets = useSafeAreaInsets();
    const { id: rawId } = useLocalSearchParams<{ id: string | string[] }>();
    const id = routeId(rawId);
    const { getPost, updatePost } = useReports();
    const { showToast } = useToast();

    const post = id ? getPost(id) : undefined;

    const [values, setValues] = useState<ReportFormValues | null>(() =>
        post ? formValuesFromPost(post) : null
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
        <EditReportForm
            type={post.type}
            values={values}
            errors={errors}
            saving={false}
            saveError={null}
            onChange={(patch) => setValues((current) => ({ ...current!, ...patch }))}
            onSave={save}
            insetsBottom={insets.bottom}
        />
    );
}

function ApiEditReportScreen() {
    const { t } = useTranslation();
    const insets = useSafeAreaInsets();
    const { id: rawId } = useLocalSearchParams<{ id: string | string[] }>();
    const id = routeId(rawId);
    const { user } = useAuth();
    const { rememberPatch, beginAction, endAction, invalidateLists } = usePostSync();
    const { showToast } = useToast();
    const reportState = usePostDetails(id);

    const sessionKey = `${user?.id ?? ""}:api`;
    const sessionKeyRef = useRef(sessionKey);

    const [values, setValues] = useState<ReportFormValues | null>(null);
    const [isLocationApproximate, setIsLocationApproximate] = useState(false);
    const [errors, setErrors] = useState<ReportFormErrors>({});
    const [saving, setSaving] = useState(false);
    const [saveError, setSaveError] = useState<string | null>(null);
    const [gone, setGone] = useState(false);
    const seededId = useRef<string | null>(null);
    const saveLock = useRef(false);
    const mounted = useRef(true);

    useEffect(() => {
        sessionKeyRef.current = sessionKey;
    }, [sessionKey]);

    useEffect(() => {
        mounted.current = true;
        return () => {
            mounted.current = false;
        };
    }, []);

    const post = reportState.post;

    useEffect(() => {
        if (!post || seededId.current === post.id) return;
        seededId.current = post.id;
        // Colour is UI-only. Keep the stored identifying details intact.
        setValues(
            formValuesFromPost({
                ...post,
                color: null,
            })
        );
        setIsLocationApproximate(post.isLocationApproximate);
        setErrors({});
        setSaveError(null);
        setGone(false);
    }, [post]);

    if (reportState.status === "loading" || (reportState.status === "ready" && post && !values)) {
        return (
            <View style={styles.screen}>
                <ScreenHeader title={t("report.editReport")} />
                <LoadingView title={t("report.loading")} />
            </View>
        );
    }

    if (reportState.status === "error") {
        return (
            <View style={styles.screen}>
                <ScreenHeader title={t("report.editReport")} />
                <ErrorState message={reportState.error ?? undefined} onRetry={reportState.retry} />
            </View>
        );
    }

    if (gone || !post || reportState.status === "notFound") {
        return (
            <View style={styles.screen}>
                <ScreenHeader title={t("report.editReport")} />
                <EmptyState
                    icon="document-outline"
                    title={t("report.notFoundTitle")}
                    message={t("report.notFoundMessage")}
                    actionLabel={t("common.goBack")}
                    onAction={() => router.back()}
                />
            </View>
        );
    }

    if (!values || !post.isOwner) {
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

    async function save() {
        if (saveLock.current || saving) return;

        const found = validateReportForApiEdit(values!, post!.type);
        setErrors(found);

        if (Object.keys(found).length > 0) {
            showToast(t("newReport.checkFields"), "error");
            return;
        }

        if (values!.latitude === null || values!.longitude === null) {
            return;
        }

        const actionKey = `update:${post!.id}`;
        if (!beginAction(actionKey)) return;

        const startedSession = sessionKeyRef.current;
        saveLock.current = true;
        setSaving(true);
        setSaveError(null);

        const request: UpdatePostRequest = {
            species: values!.species,
            animalName: post!.type === "Lost" ? nonNull(values!.animalName) : null,
            breed: nonNull(values!.breed),
            identifyingDetails: mergeIdentifyingDetails(
                values!.color,
                values!.identifyingDetails
            ),
            description: nonNull(values!.description),
            latitude: values!.latitude,
            longitude: values!.longitude,
            locationDescription: nonNull(values!.locationDescription),
            incidentAt: values!.incidentAt.toISOString(),
            isLocationApproximate,
        };

        try {
            const updated = await postsService.update(post!.id, request);
            if (!mounted.current || sessionKeyRef.current !== startedSession) return;

            rememberPatch(updated.id, patchFromDetails(updated));
            invalidateLists();
            showToast(t("report.updatedToast"));
            router.back();
        } catch (caught) {
            if (!mounted.current || sessionKeyRef.current !== startedSession) return;

            if (caught instanceof ApiError && caught.status === 404) {
                setGone(true);
                return;
            }

            const message = errorMessage(caught, t("errors.editFailed"));
            setSaveError(message);
            showToast(message, "error");
        } finally {
            endAction(actionKey);
            saveLock.current = false;
            if (mounted.current) setSaving(false);
        }
    }

    return (
        <EditReportForm
            type={post.type}
            values={values}
            errors={errors}
            saving={saving}
            saveError={saveError}
            isLocationApproximate={isLocationApproximate}
            onApproximateChange={setIsLocationApproximate}
            onChange={(patch) => {
                if (saving) return;
                setValues((current) => ({ ...current!, ...patch }));
            }}
            onSave={() => void save()}
            insetsBottom={insets.bottom}
        />
    );
}

function EditReportForm({
    type,
    values,
    errors,
    saving,
    saveError,
    isLocationApproximate,
    onApproximateChange,
    onChange,
    onSave,
    insetsBottom,
}: {
    type: PostType;
    values: ReportFormValues;
    errors: ReportFormErrors;
    saving: boolean;
    saveError: string | null;
    isLocationApproximate?: boolean;
    onApproximateChange?: (value: boolean) => void;
    onChange: (patch: Partial<ReportFormValues>) => void;
    onSave: () => void;
    insetsBottom: number;
}) {
    const { t } = useTranslation();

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
                    {type === "Lost" ? t("report.editIntroLost") : t("report.editIntroFound")}
                </Text>

                <ReportFormFields
                    type={type}
                    values={values}
                    errors={errors}
                    onChange={onChange}
                />

                {onApproximateChange && (
                    <View style={styles.approximateRow}>
                        <View style={styles.approximateCopy}>
                            <Text style={styles.approximateTitle}>
                                {t("form.approximateLocation")}
                            </Text>
                            <Text style={styles.approximateHint}>
                                {t("form.approximateLocationHint")}
                            </Text>
                        </View>
                        <Switch
                            value={!!isLocationApproximate}
                            onValueChange={onApproximateChange}
                            disabled={saving}
                            trackColor={{ true: colors.primary, false: colors.border }}
                            thumbColor={colors.white}
                            accessibilityLabel={t("form.approximateLocation")}
                        />
                    </View>
                )}

                {saveError ? (
                    <Text style={styles.saveError} accessibilityLiveRegion="polite">
                        {saveError}
                    </Text>
                ) : null}
            </ScrollView>

            <View
                style={[
                    styles.footer,
                    { paddingBottom: Math.max(insetsBottom, spacing.md) },
                ]}
            >
                <Button
                    title={saving ? t("report.savingChanges") : t("common.saveChanges")}
                    icon="checkmark"
                    onPress={onSave}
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
    intro: {
        ...typography.body,
        color: colors.secondaryText,
        marginBottom: spacing.lg,
    },
    approximateRow: {
        flexDirection: "row",
        alignItems: "center",
        gap: spacing.md,
        marginTop: spacing.md,
        paddingVertical: spacing.md,
    },
    approximateCopy: {
        flex: 1,
        gap: 4,
    },
    approximateTitle: {
        ...typography.bodyStrong,
        color: colors.text,
    },
    approximateHint: {
        ...typography.caption,
        color: colors.secondaryText,
    },
    saveError: {
        ...typography.caption,
        color: colors.danger,
        fontWeight: "600",
        marginTop: spacing.md,
    },
    footer: {
        paddingHorizontal: spacing.lg,
        paddingTop: spacing.md,
        backgroundColor: colors.surface,
        borderTopWidth: 1,
        borderTopColor: colors.border,
    },
});
