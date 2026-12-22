import { useRef, useState } from "react";
import { ScrollView, StyleSheet, Text, View } from "react-native";
import { Ionicons } from "@expo/vector-icons";
import { router } from "expo-router";
import { useTranslation } from "react-i18next";
import { useSafeAreaInsets } from "react-native-safe-area-context";

import { Button } from "../../components/Button";
import { EmptyState, ErrorState } from "../../components/EmptyState";
import { LoadingView } from "../../components/LoadingView";
import { OrganizationCard } from "../../components/OrganizationCard";
import { ReportCard } from "../../components/ReportCard";
import { ScreenHeader } from "../../components/ScreenHeader";
import { StepIndicator } from "../../components/StepIndicator";
import { colors, radius, spacing, typography } from "../../constants/theme";
import { useIsDemoSession } from "../../context/AuthContext";
import { usePublishDraft } from "../../context/PublishDraftContext";
import { usePostSync } from "../../context/PostSyncContext";
import { postsService } from "../../services/posts.service";
import { useToast } from "../../context/ToastContext";
import { useNearbyOrganizations } from "../../hooks/useNearbyOrganizations";
import { usePostActions } from "../../hooks/usePostActions";
import {
    careRecommendationText,
    disclaimerText,
    matchReasonTexts,
    observationTexts,
} from "../../i18n/aiText";
import type { AIAnalysis, PostMatch } from "../../types/ai";
import type { MatchConfidence, UrgencyLevel } from "../../types/enums";
import type { OrganizationSummary } from "../../types/organizations";
import type { AppAIAnalysis, AppPostMatch, AppPostSummary } from "../../types/ui";
import type { PostSummary } from "../../types/posts";

const URGENCY: Record<UrgencyLevel, { color: string; background: string }> = {
    Low: { color: colors.primary, background: colors.primaryLight },
    Moderate: { color: colors.warning, background: colors.warningLight },
    High: { color: colors.danger, background: colors.dangerLight },
};

type ResultMatch = {
    id: string;
    post: AppPostSummary | PostSummary;
    reasonsMatch: AppPostMatch | PostMatch;
    confidence?: MatchConfidence;
};

export default function AIResultsScreen() {
    const { t } = useTranslation();
    const insets = useSafeAreaInsets();
    const isDemo = useIsDemoSession();
    const { draft, analysis, status, analysisError, analyze, publish } = usePublishDraft();
    const { toggleSaved } = usePostActions();
    const { applyPatch, rememberPatch } = usePostSync();
    const { showToast } = useToast();

    const [publishing, setPublishing] = useState(false);
    const [published, setPublished] = useState(false);
    const imageReloadTried = useRef(new Set<string>());

    async function refreshMatchImage(postId: string) {
        if (isDemo || imageReloadTried.current.has(postId)) return;
        imageReloadTried.current.add(postId);

        try {
            const details = await postsService.details(postId);
            rememberPatch(postId, { mainImageUrl: details.mainImageUrl });
        } catch {
            imageReloadTried.current.delete(postId);
        }
    }

    const nearbyQuery =
        !isDemo &&
        draft?.type === "Found" &&
        draft.latitude !== null &&
        draft.longitude !== null
            ? {
                  latitude: draft.latitude,
                  longitude: draft.longitude,
                  radiusKm: 50,
                  limit: 5,
              }
            : null;
    const nearbyState = useNearbyOrganizations(nearbyQuery, nearbyQuery !== null);

    // Right after publishing the draft is cleared while we navigate away.
    if (published) return null;

    if (!draft) {
        return (
            <View style={styles.screen}>
                <ScreenHeader title={t("newReport.resultsTitle")} />
                <EmptyState
                    icon="document-outline"
                    title={t("newReport.noReportTitle")}
                    message={t("newReport.noReportMessage")}
                    actionLabel={t("newReport.startReport")}
                    onAction={() => router.replace("/publish")}
                />
            </View>
        );
    }

    const isLost = draft.type === "Lost";
    const accent = isLost ? colors.lost : colors.found;
    const canPublishWithoutAnalysis = !isDemo;
    const apiResult = analysis?.source === "api" ? analysis.result : null;
    const demoResult = analysis?.source === "demo" ? analysis.result : null;
    const isAiAvailable = apiResult ? apiResult.isAiAvailable : true;

    const matches: ResultMatch[] = demoResult
        ? demoResult.matches.map((match) => ({
              id: match.matchedPostId,
              post: match.post,
              reasonsMatch: match,
          }))
        : (apiResult?.matches ?? []).map((match) => ({
              id: match.post.id,
              post: match.post,
              reasonsMatch: match,
              confidence: match.confidence,
          }));

    const condition: AppAIAnalysis | AIAnalysis | null =
        demoResult?.analysis ?? apiResult?.analysis ?? null;
    const nearbyOrganizations: OrganizationSummary[] = isDemo
        ? (demoResult?.nearbyOrganizations ?? [])
        : nearbyState.status === "ready"
          ? nearbyState.organizations
          : (apiResult?.nearbyOrganizations ?? []);

    const reportType = draft.type;

    async function handlePublish() {
        if (publishing) return;
        setPublishing(true);

        try {
            const id = await publish();
            setPublished(true);
            router.replace({
                pathname: "/new-report/success",
                params: { id, type: reportType },
            });
        } catch (caught) {
            setPublishing(false);
            showToast(
                caught instanceof Error ? caught.message : t("newReport.publishFailed"),
                "error"
            );
        }
    }

    const showResults =
        status === "ready" &&
        ((isDemo && !!demoResult) || (!isDemo && !!apiResult));
    const showAnalyzeError = status === "error" || (status === "ready" && !showResults);
    const showPublishFooter = showResults || (canPublishWithoutAnalysis && showAnalyzeError);

    return (
        <View style={styles.screen}>
            <ScreenHeader title={isLost ? t("publish.lostTitle") : t("publish.foundTitle")} />

            {status === "analyzing" || status === "idle" ? (
                <LoadingView
                    title={t("newReport.analysingTitle")}
                    message={
                        isLost ? t("newReport.analysingLost") : t("newReport.analysingFound")
                    }
                />
            ) : showAnalyzeError ? (
                <View style={styles.errorWrap}>
                    <ErrorState
                        message={
                            analysisError ??
                            (canPublishWithoutAnalysis
                                ? t("newReport.analyseErrorPublish")
                                : t("newReport.analyseError"))
                        }
                        onRetry={analyze}
                    />
                </View>
            ) : (
                <ScrollView
                    contentContainerStyle={styles.content}
                    showsVerticalScrollIndicator={false}
                >
                    <StepIndicator step={2} label={t("newReport.resultsTitle")} accent={accent} />

                    {!isAiAvailable && (
                        <View style={styles.unavailable}>
                            <Ionicons name="cloud-offline-outline" size={20} color={colors.warning} />
                            <Text style={styles.unavailableText}>
                                {t("newReport.aiUnavailable")}
                            </Text>
                        </View>
                    )}

                    <View style={styles.notice}>
                        <Ionicons name="sparkles" size={20} color={colors.primary} />
                        <Text style={styles.noticeText}>
                            {t("newReport.notice")}
                        </Text>
                    </View>

                    {/* Section 1: possible matches (both flows) */}
                    <SectionTitle
                        title={t("common.possibleMatches")}
                        subtitle={
                            isLost
                                ? t("newReport.matchesSubtitleLost")
                                : t("newReport.matchesSubtitleFound")
                        }
                        count={matches.length}
                    />

                    {matches.length === 0 ? (
                        <View style={styles.emptyMatches}>
                            <Text style={styles.emptyText}>
                                {t("newReport.noMatches")}
                            </Text>
                        </View>
                    ) : (
                        <View style={styles.list}>
                            {matches.map((match) => {
                                const reasons = matchReasonTexts(t, match.reasonsMatch);

                                return (
                                    <View
                                        key={match.id}
                                        style={styles.matchBlock}
                                    >
                                        <ReportCard
                                            report={applyPatch(match.post)}
                                            onPress={() =>
                                                router.push(`/report/${match.id}`)
                                            }
                                            onToggleSave={() => {
                                                const current = applyPatch(match.post);
                                                void toggleSaved(current.id, current.isSaved);
                                            }}
                                            onImageError={() => {
                                                void refreshMatchImage(match.id);
                                            }}
                                        />
                                        {match.confidence && (
                                            <Text style={styles.confidenceText}>
                                                {t(`enums.matchConfidence.${match.confidence}`)}
                                            </Text>
                                        )}
                                        {reasons.length > 0 && (
                                            <View style={styles.reasonRow}>
                                                <Ionicons
                                                    name="sparkles-outline"
                                                    size={14}
                                                    color={colors.secondaryText}
                                                />
                                                <Text style={styles.reasonText}>
                                                    {reasons.join(" · ")}
                                                </Text>
                                            </View>
                                        )}
                                    </View>
                                );
                            })}
                        </View>
                    )}

                    {/* Sections 2 and 3: found flow only */}
                    {!isLost && condition && (
                        <ConditionReport analysis={condition} />
                    )}

                    {!isLost && (
                        <>
                            <SectionTitle
                                title={t("newReport.nearbyTitle")}
                                subtitle={t("newReport.nearbySubtitle")}
                                count={nearbyOrganizations.length}
                            />
                            {nearbyOrganizations.length === 0 ? (
                                <View style={styles.emptyMatches}>
                                    <Text style={styles.emptyText}>
                                        {t("newReport.noNearby")}
                                    </Text>
                                </View>
                            ) : (
                                <View style={styles.list}>
                                    {nearbyOrganizations.map((organization) => (
                                        <OrganizationCard
                                            key={organization.id}
                                            organization={organization}
                                            onPress={() =>
                                                router.push(`/organization/${organization.id}`)
                                            }
                                        />
                                    ))}
                                </View>
                            )}
                        </>
                    )}
                </ScrollView>
            )}

            {showPublishFooter && (
                <View
                    style={[
                        styles.footer,
                        { paddingBottom: Math.max(insets.bottom, spacing.md) },
                    ]}
                >
                    <Text style={styles.footerNote}>
                        {showAnalyzeError
                            ? t("newReport.footerNoteWithoutAi")
                            : t("newReport.footerNote")}
                    </Text>
                    <Button
                        title={t("newReport.publishReport")}
                        icon="paper-plane"
                        onPress={handlePublish}
                        loading={publishing}
                    />
                </View>
            )}
        </View>
    );
}

function SectionTitle({
    title,
    subtitle,
    count,
}: {
    title: string;
    subtitle?: string;
    count?: number;
}) {
    return (
        <View style={styles.sectionHeader}>
            <View style={styles.sectionTitleRow}>
                <Text style={styles.sectionTitle}>{title}</Text>
                {count !== undefined && (
                    <View style={styles.countBadge}>
                        <Text style={styles.countText}>{count}</Text>
                    </View>
                )}
            </View>
            {subtitle && <Text style={styles.sectionSubtitle}>{subtitle}</Text>}
        </View>
    );
}

function ConditionReport({ analysis }: { analysis: AppAIAnalysis | AIAnalysis }) {
    const { t } = useTranslation();
    const urgency = analysis.urgency ? URGENCY[analysis.urgency] : null;
    const observations = observationTexts(t, analysis);
    const careRecommendation = careRecommendationText(t, analysis);

    return (
        <>
            <SectionTitle
                title={t("newReport.conditionTitle")}
                subtitle={t("newReport.conditionSubtitle")}
            />

            <View style={styles.card}>
                {urgency && (
                    <View style={[styles.urgency, { backgroundColor: urgency.background }]}>
                        <Ionicons
                            name={analysis.urgency === "High" ? "warning" : "information-circle"}
                            size={18}
                            color={urgency.color}
                        />
                        <Text style={[styles.urgencyText, { color: urgency.color }]}>
                            {t(`enums.urgency.${analysis.urgency}`)}
                        </Text>
                    </View>
                )}

                {observations.map((observation) => (
                    <View key={observation} style={styles.bullet}>
                        <View style={styles.bulletDot} />
                        <Text style={styles.bulletText}>{observation}</Text>
                    </View>
                ))}

                {careRecommendation && (
                    <View style={styles.care}>
                        <Text style={styles.careTitle}>{t("newReport.suggestedCare")}</Text>
                        <Text style={styles.careText}>{careRecommendation}</Text>
                    </View>
                )}

                <View style={styles.disclaimer}>
                    <Ionicons name="medical-outline" size={16} color={colors.warning} />
                    <Text style={styles.disclaimerText}>{disclaimerText(t, analysis)}</Text>
                </View>
            </View>
        </>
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
    errorWrap: {
        flex: 1,
        justifyContent: "center",
    },
    notice: {
        flexDirection: "row",
        gap: spacing.md,
        alignItems: "flex-start",
        marginTop: spacing.lg,
        padding: spacing.lg,
        borderRadius: radius.md,
        backgroundColor: colors.primaryLight,
    },
    noticeText: {
        ...typography.caption,
        flex: 1,
        color: colors.primaryDark,
    },
    unavailable: {
        flexDirection: "row",
        gap: spacing.md,
        alignItems: "flex-start",
        marginTop: spacing.lg,
        padding: spacing.lg,
        borderRadius: radius.md,
        backgroundColor: colors.warningLight,
    },
    unavailableText: {
        ...typography.caption,
        flex: 1,
        color: colors.warning,
    },
    sectionHeader: {
        marginTop: spacing.xl,
        marginBottom: spacing.md,
        gap: 2,
    },
    sectionTitleRow: {
        flexDirection: "row",
        alignItems: "center",
        gap: spacing.sm,
    },
    sectionTitle: {
        ...typography.title,
        color: colors.text,
    },
    sectionSubtitle: {
        ...typography.caption,
        color: colors.secondaryText,
    },
    countBadge: {
        minWidth: 24,
        height: 24,
        borderRadius: 12,
        paddingHorizontal: 7,
        alignItems: "center",
        justifyContent: "center",
        backgroundColor: colors.muted,
    },
    countText: {
        ...typography.label,
        color: colors.text,
    },
    list: {
        gap: spacing.md,
    },
    matchBlock: {
        gap: spacing.xs + 2,
    },
    confidenceText: {
        ...typography.label,
        color: colors.primaryDark,
        paddingHorizontal: spacing.sm,
    },
    reasonRow: {
        flexDirection: "row",
        alignItems: "center",
        gap: 6,
        paddingHorizontal: spacing.sm,
    },
    reasonText: {
        ...typography.caption,
        flex: 1,
        color: colors.secondaryText,
    },
    emptyMatches: {
        padding: spacing.lg,
        borderRadius: radius.md,
        backgroundColor: colors.surface,
        borderWidth: 1,
        borderColor: colors.border,
    },
    emptyText: {
        ...typography.caption,
        color: colors.secondaryText,
    },
    card: {
        padding: spacing.lg,
        gap: spacing.md,
        borderRadius: radius.lg,
        backgroundColor: colors.surface,
        borderWidth: 1,
        borderColor: colors.border,
    },
    urgency: {
        flexDirection: "row",
        alignItems: "center",
        gap: spacing.sm,
        alignSelf: "flex-start",
        paddingHorizontal: spacing.md,
        paddingVertical: spacing.sm,
        borderRadius: radius.pill,
    },
    urgencyText: {
        ...typography.label,
    },
    bullet: {
        flexDirection: "row",
        gap: spacing.md,
        alignItems: "flex-start",
    },
    bulletDot: {
        width: 6,
        height: 6,
        borderRadius: 3,
        marginTop: 8,
        backgroundColor: colors.found,
    },
    bulletText: {
        ...typography.body,
        flex: 1,
        color: colors.text,
    },
    care: {
        padding: spacing.md,
        gap: 4,
        borderRadius: radius.md,
        backgroundColor: colors.background,
    },
    careTitle: {
        ...typography.label,
        color: colors.text,
    },
    careText: {
        ...typography.caption,
        color: colors.secondaryText,
    },
    disclaimer: {
        flexDirection: "row",
        gap: spacing.sm,
        alignItems: "flex-start",
        padding: spacing.md,
        borderRadius: radius.md,
        backgroundColor: colors.warningLight,
    },
    disclaimerText: {
        ...typography.caption,
        flex: 1,
        color: colors.warning,
    },
    footer: {
        gap: spacing.sm,
        paddingHorizontal: spacing.lg,
        paddingTop: spacing.md,
        backgroundColor: colors.surface,
        borderTopWidth: 1,
        borderTopColor: colors.border,
    },
    footerNote: {
        ...typography.caption,
        color: colors.secondaryText,
        textAlign: "center",
    },
});
