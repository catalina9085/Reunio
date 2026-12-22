import { useEffect, useMemo, useRef, useState } from "react";
import {
    ActivityIndicator,
    FlatList,
    KeyboardAvoidingView,
    Platform,
    Pressable,
    ScrollView,
    StyleSheet,
    Text,
    TextInput,
    View,
    useWindowDimensions,
} from "react-native";
import { Ionicons } from "@expo/vector-icons";
import { Image } from "expo-image";
import { router, useLocalSearchParams } from "expo-router";
import { useTranslation } from "react-i18next";

import { Avatar } from "../../../components/Avatar";
import { BottomSheet } from "../../../components/BottomSheet";
import { Button } from "../../../components/Button";
import { CommentComposer } from "../../../components/CommentComposer";
import { CommentItem } from "../../../components/CommentItem";
import { ConfirmDialog } from "../../../components/ConfirmDialog";
import { EmptyState, ErrorState } from "../../../components/EmptyState";
import { LoadingView } from "../../../components/LoadingView";
import { LocationPreview, openInMaps } from "../../../components/LocationPreview";
import { ScreenHeader } from "../../../components/ScreenHeader";
import { StatusBadge } from "../../../components/StatusBadge";
import { colors, radius, spacing, typography } from "../../../constants/theme";
import { useIsDemoSession } from "../../../context/AuthContext";
import { usePostSync } from "../../../context/PostSyncContext";
import { useReports } from "../../../context/ReportsContext";
import { useToast } from "../../../context/ToastContext";
import { usePostActions } from "../../../hooks/usePostActions";
import { usePostComments } from "../../../hooks/usePostComments";
import { usePostDetails } from "../../../hooks/usePostDetails";
import { useFormat } from "../../../i18n/useFormat";
import type { ReportReason } from "../../../types/enums";
import { authorDisplayName } from "../../../utils/authors";
import { errorMessage } from "../../../utils/cursor";

const COMMENTS_PAGE = 5;

const REASONS: ReportReason[] = ["IncorrectInformation", "Spam", "InappropriateContent", "Other"];

function routeId(value: string | string[] | undefined): string | undefined {
    if (Array.isArray(value)) return value[0];
    return value;
}

export default function ReportDetailsScreen() {
    const { t } = useTranslation();
    const { formatDate, formatDateTime, speciesLabel, speciesLabelLower } = useFormat();
    const { id: rawId } = useLocalSearchParams<{ id: string | string[] }>();
    const id = routeId(rawId);
    const { width } = useWindowDimensions();
    const isDemo = useIsDemoSession();
    const { addComment } = useReports();
    const { toggleSaved, resolvePost, reportPost } = usePostActions();
    const { rememberPatch } = usePostSync();
    const { showToast } = useToast();
    const reportState = usePostDetails(id);
    const commentsState = usePostComments(id);

    const post = reportState.post;
    const comments = commentsState.items;

    const [menuOpen, setMenuOpen] = useState(false);
    const [resolveOpen, setResolveOpen] = useState(false);
    const [reportOpen, setReportOpen] = useState(false);
    const [reason, setReason] = useState<ReportReason | null>(null);
    const [reportDetails, setReportDetails] = useState("");
    const [reporting, setReporting] = useState(false);
    const [resolving, setResolving] = useState(false);
    const [saving, setSaving] = useState(false);
    const [imageIndex, setImageIndex] = useState(0);
    const [visibleComments, setVisibleComments] = useState(COMMENTS_PAGE);
    const imageReloadTried = useRef(false);

    useEffect(() => {
        imageReloadTried.current = false;
    }, [id]);

    const images = useMemo(
        () =>
            post
                ? [...post.images].sort((a, b) => a.sortOrder - b.sortOrder)
                : [],
        [post]
    );

    if (reportState.status === "loading") {
        return (
            <View style={styles.screen}>
                <ScreenHeader />
                <LoadingView title={t("report.loading")} />
            </View>
        );
    }

    if (reportState.status === "error") {
        return (
            <View style={styles.screen}>
                <ScreenHeader />
                <ErrorState message={reportState.error ?? undefined} onRetry={reportState.retry} />
            </View>
        );
    }

    if (!post || reportState.status === "notFound") {
        return (
            <View style={styles.screen}>
                <ScreenHeader />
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

    const resolved = post.status === "Resolved";
    const species = speciesLabel(post.species);
    const title =
        post.animalName ??
        t("report.unnamed", { species, speciesLower: speciesLabelLower(post.species) });
    const hasLocation = post.latitude !== null && post.longitude !== null;
    const authorName = authorDisplayName(post.author, t("common.deletedUser"));
    const shownComments = commentsState.paginatesLocally
        ? comments.slice(0, visibleComments)
        : comments;
    const hiddenComments = commentsState.paginatesLocally
        ? comments.length - shownComments.length
        : 0;
    const commentCount = isDemo ? comments.length : post.commentCount;
    const commentsReady = commentsState.status === "ready";
    const commentsEmpty =
        commentsReady && comments.length === 0 && commentCount === 0;

    async function submitReport() {
        if (!reason || reporting) return;

        const details = reportDetails.trim();
        if (reason === "Other" && details.length === 0) {
            showToast(t("report.reportDetailsRequired"), "error");
            return;
        }

        setReporting(true);
        try {
            const sent = await reportPost(post!.id, {
                reason,
                details: details || null,
            });
            if (!sent) return;
            setReportOpen(false);
            setReason(null);
            setReportDetails("");
            showToast(t("report.reportThanks"));
        } catch (caught) {
            showToast(errorMessage(caught, t("report.reportFailed")), "error");
        } finally {
            setReporting(false);
        }
    }

    async function confirmResolve() {
        if (resolving) return;

        setResolving(true);
        try {
            const resolvedOk = await resolvePost(post!.id);
            if (!resolvedOk) return;
            setResolveOpen(false);
            showToast(t("report.resolvedToast"));
            if (!isDemo) reportState.reload();
        } catch (caught) {
            showToast(errorMessage(caught, t("errors.resolveFailed")), "error");
        } finally {
            setResolving(false);
        }
    }

    async function handleToggleSave() {
        if (saving) return;

        setSaving(true);
        try {
            await toggleSaved(post!.id, post!.isSaved);
        } finally {
            setSaving(false);
        }
    }

    const details: { icon: keyof typeof Ionicons.glyphMap; label: string; value: string }[] = [];

    if (post.identifyingDetails) {
        details.push({
            icon: "finger-print-outline",
            label: t("form.identifying"),
            value: post.identifyingDetails,
        });
    }
    if (post.color) {
        details.push({ icon: "color-palette-outline", label: t("form.colour"), value: post.color });
    }
    if (post.locationDescription) {
        details.push({
            icon: "location-outline",
            label: post.type === "Lost" ? t("report.lastSeen") : t("report.foundAt"),
            value: post.locationDescription,
        });
    }
    if (post.incidentAt) {
        details.push({
            icon: "calendar-outline",
            label:
                post.type === "Lost" ? t("report.dateTimeLost") : t("report.dateTimeFound"),
            value: formatDateTime(post.incidentAt),
        });
    }

    return (
        <KeyboardAvoidingView
            style={styles.screen}
            behavior={Platform.OS === "ios" ? "padding" : undefined}
        >
            <ScreenHeader
                center={<StatusBadge type={post.type} resolved={resolved} />}
                right={
                    <Pressable
                        onPress={() => setMenuOpen(true)}
                        style={styles.moreButton}
                        accessibilityRole="button"
                        accessibilityLabel={t("report.moreOptions")}
                    >
                        <Ionicons name="ellipsis-horizontal" size={22} color={colors.text} />
                    </Pressable>
                }
            />

            <ScrollView
                showsVerticalScrollIndicator={false}
                keyboardShouldPersistTaps="handled"
                contentContainerStyle={styles.content}
            >
                {/* Gallery */}
                {images.length > 0 ? (
                    <View>
                        <FlatList
                            data={images}
                            keyExtractor={(image) => image.id}
                            horizontal
                            pagingEnabled
                            showsHorizontalScrollIndicator={false}
                            onMomentumScrollEnd={(event) =>
                                setImageIndex(
                                    Math.round(event.nativeEvent.contentOffset.x / width)
                                )
                            }
                            renderItem={({ item }) => (
                                <Image
                                    source={{ uri: item.url }}
                                    style={{ width, height: 320 }}
                                    contentFit="cover"
                                    transition={150}
                                    onError={() => {
                                        if (isDemo || imageReloadTried.current) return;
                                        imageReloadTried.current = true;
                                        reportState.reload();
                                    }}
                                />
                            )}
                        />
                        {resolved && <View style={styles.resolvedOverlay} pointerEvents="none" />}
                        {images.length > 1 && (
                            <View style={styles.dots}>
                                {images.map((image, index) => (
                                    <View
                                        key={image.id}
                                        style={[styles.dot, index === imageIndex && styles.dotActive]}
                                    />
                                ))}
                            </View>
                        )}
                    </View>
                ) : (
                    <View style={[styles.noImage, { width }]}>
                        <Ionicons name="paw" size={56} color={colors.secondaryText} />
                        <Text style={styles.noImageText}>{t("report.noPhoto")}</Text>
                    </View>
                )}

                <View style={styles.body}>
                    {resolved && (
                        <View style={styles.resolvedBanner}>
                            <Ionicons name="checkmark-circle" size={20} color={colors.primary} />
                            <Text style={styles.resolvedText}>
                                {post.resolvedAt
                                    ? t("report.resolvedBannerOn", {
                                          date: formatDate(post.resolvedAt),
                                      })
                                    : t("report.resolvedBanner")}
                            </Text>
                        </View>
                    )}

                    <Text style={styles.title}>{title}</Text>
                    <Text style={styles.subtitle}>
                        {post.breed ? `${species} · ${post.breed}` : species}
                    </Text>

                    {/* Author */}
                    <View style={styles.author}>
                        <Avatar
                            name={authorName}
                            imageUrl={post.author.profileImageUrl}
                            size={40}
                        />
                        <View style={{ flex: 1 }}>
                            <Text style={styles.authorName}>
                                {post.isOwner
                                    ? t("report.authorYou", { name: authorName })
                                    : authorName}
                            </Text>
                            <Text style={styles.authorMeta}>
                                {t("report.published", { date: formatDate(post.createdAt) })}
                            </Text>
                        </View>
                    </View>

                    {/* Actions */}
                    <View style={styles.actions}>
                        {post.isOwner ? (
                            <>
                                {!resolved && (
                                    <Button
                                        title={t("report.markResolved")}
                                        icon="checkmark-circle-outline"
                                        onPress={() => setResolveOpen(true)}
                                    />
                                )}
                                <Button
                                    title={t("report.editReport")}
                                    variant="secondary"
                                    icon="create-outline"
                                    onPress={() => router.push(`/report/${post.id}/edit`)}
                                />
                            </>
                        ) : (
                            <>
                                <Button
                                    title={post.isSaved ? t("account.saved") : t("report.save")}
                                    variant={post.isSaved ? "secondary" : "primary"}
                                    icon={post.isSaved ? "bookmark" : "bookmark-outline"}
                                    loading={saving}
                                    onPress={() => {
                                        void handleToggleSave();
                                    }}
                                />
                                {hasLocation && (
                                    <Button
                                        title={t("report.viewLocation")}
                                        variant="secondary"
                                        icon="navigate-outline"
                                        onPress={() =>
                                            openInMaps(
                                                post.latitude!,
                                                post.longitude!,
                                                post.locationDescription
                                            )
                                        }
                                    />
                                )}
                            </>
                        )}
                    </View>

                    {/* Details */}
                    <View style={styles.card}>
                        {details.map((row, index) => (
                            <View
                                key={row.label}
                                style={[styles.detailRow, index > 0 && styles.detailBorder]}
                            >
                                <Ionicons name={row.icon} size={19} color={colors.primary} />
                                <View style={{ flex: 1 }}>
                                    <Text style={styles.detailLabel}>{row.label}</Text>
                                    <Text style={styles.detailValue}>{row.value}</Text>
                                </View>
                            </View>
                        ))}
                    </View>

                    {!!post.description && (
                        <>
                            <Text style={styles.sectionTitle}>{t("report.descriptionTitle")}</Text>
                            <Text style={styles.description}>{post.description}</Text>
                        </>
                    )}

                    {hasLocation && (
                        <>
                            <Text style={styles.sectionTitle}>{t("report.locationTitle")}</Text>
                            <LocationPreview
                                latitude={post.latitude!}
                                longitude={post.longitude!}
                                type={post.type}
                                approximate={post.isLocationApproximate}
                                label={post.locationDescription}
                            />
                        </>
                    )}

                    {/* Comments */}
                    <View style={styles.commentsHeader}>
                        <Text style={styles.sectionTitleInline}>{t("comments.title")}</Text>
                        <View style={styles.countBadge}>
                            <Text style={styles.countText}>{commentCount}</Text>
                        </View>
                    </View>

                    {commentsState.status === "loading" ? (
                        <View style={styles.noComments}>
                            <ActivityIndicator color={colors.primary} />
                            <Text style={styles.noCommentsText}>{t("comments.loading")}</Text>
                        </View>
                    ) : commentsState.status === "error" ? (
                        <ErrorState
                            message={commentsState.error ?? t("comments.loadFailed")}
                            onRetry={commentsState.retry}
                        />
                    ) : commentsEmpty ? (
                        <View style={styles.noComments}>
                            <Ionicons name="chatbubbles-outline" size={28} color={colors.secondaryText} />
                            <Text style={styles.noCommentsText}>
                                {t("comments.empty")}
                            </Text>
                        </View>
                    ) : (
                        <View>
                            {shownComments.map((comment) => (
                                <CommentItem key={comment.id} comment={comment} />
                            ))}
                            {hiddenComments > 0 && (
                                <Button
                                    title={t("comments.loadMore", {
                                        count: Math.min(hiddenComments, COMMENTS_PAGE),
                                    })}
                                    variant="ghost"
                                    onPress={() =>
                                        setVisibleComments((current) => current + COMMENTS_PAGE)
                                    }
                                />
                            )}
                            {!commentsState.paginatesLocally && commentsState.hasMore && (
                                <Button
                                    title={t("comments.loadMoreUnknown")}
                                    variant="ghost"
                                    loading={commentsState.isLoadingMore}
                                    onPress={() => void commentsState.loadMore()}
                                />
                            )}
                        </View>
                    )}
                </View>
            </ScrollView>

            <CommentComposer
                onSubmit={async (text) => {
                    try {
                        if (isDemo) {
                            await addComment(post.id, text);
                            // Make sure the new comment is on screen.
                            setVisibleComments(Number.MAX_SAFE_INTEGER);
                            return;
                        }

                        await commentsState.createComment(text);
                        rememberPatch(post.id, { commentCount: post.commentCount + 1 });
                        reportState.reload();
                    } catch (caught) {
                        throw new Error(
                            errorMessage(caught, t("errors.commentSendFailed"))
                        );
                    }
                }}
            />

            {/* More options */}
            <BottomSheet visible={menuOpen} onClose={() => setMenuOpen(false)}>
                {post.isOwner ? (
                    <>
                        <MenuRow
                            icon="create-outline"
                            label={t("report.editReport")}
                            onPress={() => {
                                setMenuOpen(false);
                                router.push(`/report/${post.id}/edit`);
                            }}
                        />
                        {!resolved && (
                            <MenuRow
                                icon="checkmark-circle-outline"
                                label={t("report.markResolved")}
                                onPress={() => {
                                    setMenuOpen(false);
                                    setResolveOpen(true);
                                }}
                            />
                        )}
                    </>
                ) : (
                    <MenuRow
                        icon="flag-outline"
                        label={t("report.reportPost")}
                        onPress={() => {
                            setMenuOpen(false);
                            setReportOpen(true);
                        }}
                    />
                )}
                <MenuRow
                    icon="close"
                    label={t("common.cancel")}
                    muted
                    onPress={() => setMenuOpen(false)}
                />
            </BottomSheet>

            {/* Report post */}
            <BottomSheet
                visible={reportOpen}
                onClose={() => setReportOpen(false)}
                title={t("report.reportTitle")}
            >
                <Text style={styles.reportIntro}>{t("report.reportIntro")}</Text>
                {REASONS.map((item) => {
                    const selected = reason === item;

                    return (
                        <Pressable
                            key={item}
                            onPress={() => setReason(item)}
                            style={styles.reasonRow}
                            accessibilityRole="radio"
                            accessibilityState={{ selected }}
                        >
                            <Ionicons
                                name={selected ? "radio-button-on" : "radio-button-off"}
                                size={22}
                                color={selected ? colors.primary : colors.secondaryText}
                            />
                            <Text style={styles.reasonText}>{t(`enums.reportReason.${item}`)}</Text>
                        </Pressable>
                    );
                })}
                <TextInput
                    value={reportDetails}
                    onChangeText={setReportDetails}
                    placeholder={t("report.reportDetailsPlaceholder")}
                    placeholderTextColor={colors.secondaryText}
                    multiline
                    style={styles.reportInput}
                    maxLength={500}
                />
                <Button
                    title={t("report.sendReport")}
                    variant="danger"
                    onPress={submitReport}
                    disabled={!reason}
                    loading={reporting}
                    style={{ marginTop: spacing.lg }}
                />
            </BottomSheet>

            <ConfirmDialog
                visible={resolveOpen}
                title={t("report.resolveTitle")}
                message={t("report.resolveMessage")}
                confirmLabel={t("report.markResolved")}
                loading={resolving}
                onCancel={() => {
                    if (!resolving) setResolveOpen(false);
                }}
                onConfirm={() => {
                    void confirmResolve();
                }}
            />
        </KeyboardAvoidingView>
    );
}

function MenuRow({
    icon,
    label,
    onPress,
    muted,
}: {
    icon: keyof typeof Ionicons.glyphMap;
    label: string;
    onPress: () => void;
    muted?: boolean;
}) {
    return (
        <Pressable
            onPress={onPress}
            style={({ pressed }) => [styles.menuRow, pressed && { opacity: 0.6 }]}
            accessibilityRole="button"
        >
            <Ionicons
                name={icon}
                size={22}
                color={muted ? colors.secondaryText : colors.text}
            />
            <Text style={[styles.menuLabel, muted && { color: colors.secondaryText }]}>
                {label}
            </Text>
        </Pressable>
    );
}

const styles = StyleSheet.create({
    screen: {
        flex: 1,
        backgroundColor: colors.background,
    },
    content: {
        paddingBottom: spacing.xl,
    },
    moreButton: {
        width: 44,
        height: 44,
        alignItems: "center",
        justifyContent: "center",
    },
    dots: {
        position: "absolute",
        bottom: spacing.md,
        alignSelf: "center",
        flexDirection: "row",
        gap: 6,
    },
    dot: {
        width: 7,
        height: 7,
        borderRadius: 3.5,
        backgroundColor: "rgba(255,255,255,0.6)",
    },
    dotActive: {
        width: 20,
        backgroundColor: colors.white,
    },
    resolvedOverlay: {
        ...StyleSheet.absoluteFill,
        backgroundColor: "rgba(245,247,244,0.5)",
    },
    noImage: {
        height: 220,
        alignItems: "center",
        justifyContent: "center",
        gap: spacing.sm,
        backgroundColor: colors.muted,
    },
    noImageText: {
        ...typography.caption,
        color: colors.secondaryText,
    },
    body: {
        padding: spacing.lg,
    },
    resolvedBanner: {
        flexDirection: "row",
        alignItems: "center",
        gap: spacing.sm,
        padding: spacing.md,
        marginBottom: spacing.lg,
        borderRadius: radius.md,
        backgroundColor: colors.primaryLight,
    },
    resolvedText: {
        ...typography.caption,
        flex: 1,
        color: colors.primaryDark,
        fontWeight: "600",
    },
    title: {
        ...typography.largeTitle,
        color: colors.text,
    },
    subtitle: {
        ...typography.body,
        color: colors.secondaryText,
        marginTop: 2,
    },
    author: {
        flexDirection: "row",
        alignItems: "center",
        gap: spacing.md,
        marginTop: spacing.lg,
    },
    authorName: {
        ...typography.bodyStrong,
        color: colors.text,
    },
    authorMeta: {
        ...typography.caption,
        color: colors.secondaryText,
    },
    actions: {
        gap: spacing.sm,
        marginVertical: spacing.xl,
    },
    card: {
        borderRadius: radius.lg,
        borderWidth: 1,
        borderColor: colors.border,
        backgroundColor: colors.surface,
        paddingHorizontal: spacing.lg,
    },
    detailRow: {
        flexDirection: "row",
        gap: spacing.md,
        paddingVertical: spacing.md + 2,
    },
    detailBorder: {
        borderTopWidth: 1,
        borderTopColor: colors.border,
    },
    detailLabel: {
        ...typography.caption,
        color: colors.secondaryText,
    },
    detailValue: {
        ...typography.body,
        color: colors.text,
    },
    sectionTitle: {
        ...typography.heading,
        color: colors.text,
        marginTop: spacing.xl,
        marginBottom: spacing.sm,
    },
    description: {
        ...typography.body,
        color: colors.text,
    },
    commentsHeader: {
        flexDirection: "row",
        alignItems: "center",
        gap: spacing.sm,
        marginTop: spacing.xl + spacing.sm,
        marginBottom: spacing.xs,
    },
    sectionTitleInline: {
        ...typography.heading,
        color: colors.text,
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
    noComments: {
        alignItems: "center",
        gap: spacing.sm,
        paddingVertical: spacing.xl,
    },
    noCommentsText: {
        ...typography.body,
        color: colors.secondaryText,
        textAlign: "center",
    },
    menuRow: {
        flexDirection: "row",
        alignItems: "center",
        gap: spacing.lg,
        minHeight: 52,
    },
    menuLabel: {
        ...typography.subheading,
        color: colors.text,
    },
    reportIntro: {
        ...typography.caption,
        color: colors.secondaryText,
        marginTop: -spacing.sm,
        marginBottom: spacing.md,
    },
    reasonRow: {
        flexDirection: "row",
        alignItems: "center",
        gap: spacing.md,
        minHeight: 48,
    },
    reasonText: {
        ...typography.body,
        flex: 1,
        color: colors.text,
    },
    reportInput: {
        ...typography.body,
        minHeight: 80,
        marginTop: spacing.sm,
        padding: spacing.md,
        textAlignVertical: "top",
        color: colors.text,
        backgroundColor: colors.background,
        borderRadius: radius.md,
    },
});
