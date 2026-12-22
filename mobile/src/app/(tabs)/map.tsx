import { useEffect, useMemo, useRef, useState } from "react";
import {
    ActivityIndicator,
    Keyboard,
    Pressable,
    ScrollView,
    StyleSheet,
    Text,
    View,
} from "react-native";
import { Ionicons } from "@expo/vector-icons";
import { router } from "expo-router";
import { useTranslation } from "react-i18next";
import MapView, { Marker, type Region } from "react-native-maps";
import { useSafeAreaInsets } from "react-native-safe-area-context";

import { EmptyState, ErrorState } from "../../components/EmptyState";
import { FilterChip } from "../../components/FilterChip";
import { FiltersSheet } from "../../components/FiltersSheet";
import { OrganizationCard } from "../../components/OrganizationCard";
import { ReportCard } from "../../components/ReportCard";
import { SearchBar } from "../../components/SearchBar";
import { colors, radius, shadows, spacing, typography } from "../../constants/theme";
import { useIsDemoSession } from "../../context/AuthContext";
import { useToast } from "../../context/ToastContext";
import { useExpiredImageRetry } from "../../hooks/useExpiredImageRetry";
import { useMapMarkers, type MapPost } from "../../hooks/useMapMarkers";
import { usePostActions } from "../../hooks/usePostActions";
import { useFormat } from "../../i18n/useFormat";
import type { OrganizationSummary } from "../../types/organizations";
import { clusterItems, type ClusterInput } from "../../utils/cluster";
import {
    EMPTY_ADVANCED_FILTERS,
    countActiveAdvancedFilters,
    type AdvancedFilters,
} from "../../utils/filters";
import { haversineKm, regionContains, ROMANIA_REGION } from "../../utils/geo";
import {
    geocodeAddress,
    getCurrentCoordinates,
    type Coordinates,
} from "../../utils/location";

type MapItem =
    | { kind: "post"; post: MapPost }
    | { kind: "org"; organization: OrganizationSummary };

type Selection = { kind: "post" | "org"; id: string } | null;

type Categories = { lost: boolean; found: boolean; ngo: boolean; clinic: boolean };

const MARKER_STYLE = {
    lost: { color: colors.lost, icon: "alert" },
    found: { color: colors.found, icon: "paw" },
    ngo: { color: colors.ngo, icon: "heart" },
    clinic: { color: colors.clinic, icon: "medical" },
} as const;

function markerKind(item: MapItem): keyof typeof MARKER_STYLE {
    if (item.kind === "post") return item.post.type === "Lost" ? "lost" : "found";
    return item.organization.type === "NGO" ? "ngo" : "clinic";
}

export default function MapScreen() {
    const { t } = useTranslation();
    const { speciesLabel, postTypeLabel } = useFormat();
    const insets = useSafeAreaInsets();
    const mapRef = useRef<MapView>(null);
    const isDemo = useIsDemoSession();
    const { toggleSaved } = usePostActions();
    const { showToast } = useToast();

    const [categories, setCategories] = useState<Categories>({
        lost: true,
        found: true,
        ngo: true,
        clinic: true,
    });
    const [advanced, setAdvanced] = useState<AdvancedFilters>(EMPTY_ADVANCED_FILTERS);
    const [filtersOpen, setFiltersOpen] = useState(false);
    const [region, setRegion] = useState<Region>(ROMANIA_REGION);
    const [selection, setSelection] = useState<Selection>(null);
    const [query, setQuery] = useState("");
    const [searchFocused, setSearchFocused] = useState(false);
    const [searching, setSearching] = useState(false);
    const [locating, setLocating] = useState(false);
    const [userLocation, setUserLocation] = useState<Coordinates | null>(null);
    const [trackViews, setTrackViews] = useState(true);
    const [previewHeight, setPreviewHeight] = useState(0);

    const markers = useMapMarkers(region, categories, advanced);
    const onImageError = useExpiredImageRetry(markers.retry, !isDemo);
    const posts = markers.posts;
    const organizations = markers.organizations;

    // --- Data for the visible area ---------------------------------------------

    const items = useMemo<MapItem[]>(() => {
        const list: MapItem[] = [];

        for (const post of posts) {
            if (post.latitude === null || post.longitude === null) continue;
            list.push({ kind: "post", post });
        }

        for (const organization of organizations) {
            list.push({ kind: "org", organization });
        }

        return list;
    }, [posts, organizations]);

    const clusters = useMemo(() => {
        const expanded: Region = {
            ...region,
            latitudeDelta: region.latitudeDelta * 1.15,
            longitudeDelta: region.longitudeDelta * 1.15,
        };

        const inputs: ClusterInput<MapItem>[] = items
            .map((item): ClusterInput<MapItem> | null => {
                const point =
                    item.kind === "post"
                        ? { latitude: item.post.latitude, longitude: item.post.longitude }
                        : item.organization;

                if (
                    typeof point.latitude !== "number" ||
                    typeof point.longitude !== "number" ||
                    !Number.isFinite(point.latitude) ||
                    !Number.isFinite(point.longitude)
                ) {
                    return null;
                }

                return {
                    id:
                        item.kind === "post"
                            ? `post-${item.post.id}`
                            : `org-${item.organization.id}`,
                    latitude: point.latitude,
                    longitude: point.longitude,
                    data: item,
                };
            })
            .filter((input): input is ClusterInput<MapItem> => input !== null)
            .filter((input) =>
                regionContains(expanded, input.latitude, input.longitude)
            );

        return clusterItems(inputs, region);
    }, [items, region]);

    // Custom marker views need a moment to render before snapshotting.
    useEffect(() => {
        // eslint-disable-next-line react-hooks/set-state-in-effect
        setTrackViews(true);
        const timer = setTimeout(() => setTrackViews(false), 700);
        return () => clearTimeout(timer);
    }, [clusters, selection]);

    const selectedPost =
        selection?.kind === "post"
            ? posts.find((post) => post.id === selection.id)
            : undefined;

    const selectedOrganization = useMemo(() => {
        if (selection?.kind !== "org") return undefined;

        const organization = organizations.find((item) => item.id === selection.id);
        if (!organization) return undefined;

        return {
            ...organization,
            distanceKm: userLocation
                ? haversineKm(
                      userLocation.latitude,
                      userLocation.longitude,
                      organization.latitude,
                      organization.longitude
                  )
                : null,
        };
    }, [selection, userLocation, organizations]);

    // --- Search ------------------------------------------------------------------

    const suggestions = useMemo(() => {
        const text = query.trim().toLowerCase();
        if (text.length < 2) return [];

        const postMatches = posts
            .filter(
                (post) =>
                    post.status === "Active" &&
                    post.latitude !== null &&
                    [
                        post.animalName,
                        post.breed,
                        post.species,
                        speciesLabel(post.species),
                        post.shortDescription,
                        post.locationDescription,
                    ]
                        .filter(Boolean)
                        .join(" ")
                        .toLowerCase()
                        .includes(text)
            )
            .slice(0, 3)
            .map((post) => ({ kind: "post" as const, post }));

        const organizationMatches = organizations
            .filter((item) => item.name.toLowerCase().includes(text))
            .slice(0, 3)
            .map((organization) => ({ kind: "org" as const, organization }));

        return [...postMatches, ...organizationMatches];
    }, [query, posts, organizations, speciesLabel]);

    function flyTo(coordinates: Coordinates, zoom = 0.05) {
        const next: Region = {
            ...coordinates,
            latitudeDelta: zoom,
            longitudeDelta: zoom,
        };
        mapRef.current?.animateToRegion(next, 700);
    }

    function selectItem(item: MapItem) {
        Keyboard.dismiss();
        setSearchFocused(false);

        if (item.kind === "post" && item.post.latitude !== null && item.post.longitude !== null) {
            setSelection({ kind: "post", id: item.post.id });
            flyTo({ latitude: item.post.latitude, longitude: item.post.longitude }, 0.03);
        } else if (item.kind === "org") {
            setSelection({ kind: "org", id: item.organization.id });
            flyTo(item.organization, 0.03);
        }
    }

    async function searchPlace() {
        const text = query.trim();
        if (!text) return;

        Keyboard.dismiss();
        setSearchFocused(false);
        setSearching(true);

        // Suggestions are reports and organisations; a submit searches places.
        const place = await geocodeAddress(`${text}, Romania`);
        setSearching(false);

        if (place) {
            setSelection(null);
            flyTo(place, 0.08);
        } else if (suggestions.length > 0) {
            selectItem(suggestions[0]);
        } else {
            showToast(t("map.placeNotFound"), "error");
        }
    }

    async function locateMe() {
        setLocating(true);
        const position = await getCurrentCoordinates();
        setLocating(false);

        if (position) {
            setUserLocation(position);
            flyTo(position, 0.06);
        }
    }

    function toggleCategory(key: keyof Categories) {
        setCategories((current) => ({ ...current, [key]: !current[key] }));
        setSelection(null);
    }

    const activeFilters = countActiveAdvancedFilters(advanced);
    const previewBottom = spacing.lg;

    return (
        <View style={styles.screen}>
            <MapView
                ref={mapRef}
                style={StyleSheet.absoluteFill}
                initialRegion={ROMANIA_REGION}
                onRegionChangeComplete={setRegion}
                onPress={() => {
                    Keyboard.dismiss();
                    setSearchFocused(false);
                    setSelection(null);
                }}
                showsUserLocation={!!userLocation}
                showsMyLocationButton={false}
                toolbarEnabled={false}
                rotateEnabled={false}
                moveOnMarkerPress={false}
            >
                {clusters.map((cluster) => {
                    if (cluster.kind === "cluster") {
                        const size = Math.min(58, 38 + cluster.items.length * 2);

                        return (
                            <Marker
                                key={cluster.id}
                                coordinate={{
                                    latitude: cluster.latitude,
                                    longitude: cluster.longitude,
                                }}
                                tracksViewChanges={trackViews}
                                onPress={(event) => {
                                    event.stopPropagation();
                                    flyTo(
                                        { latitude: cluster.latitude, longitude: cluster.longitude },
                                        Math.max(region.latitudeDelta / 3, 0.04)
                                    );
                                }}
                            >
                                <View
                                    style={[
                                        styles.cluster,
                                        { width: size, height: size, borderRadius: size / 2 },
                                    ]}
                                >
                                    <Text style={styles.clusterText}>{cluster.items.length}</Text>
                                </View>
                            </Marker>
                        );
                    }

                    const item = cluster.item.data;
                    const kind = markerKind(item);
                    const style = MARKER_STYLE[kind];
                    const id =
                        item.kind === "post" ? item.post.id : item.organization.id;
                    const selected = selection?.kind === item.kind && selection.id === id;

                    return (
                        <Marker
                            key={cluster.item.id}
                            coordinate={{
                                latitude: cluster.item.latitude,
                                longitude: cluster.item.longitude,
                            }}
                            tracksViewChanges={trackViews}
                            zIndex={selected ? 10 : 1}
                            onPress={(event) => {
                                event.stopPropagation();
                                selectItem(item);
                            }}
                        >
                            <View
                                style={[
                                    styles.marker,
                                    { backgroundColor: style.color },
                                    selected && styles.markerSelected,
                                ]}
                            >
                                <Ionicons name={style.icon} size={selected ? 20 : 16} color={colors.white} />
                            </View>
                        </Marker>
                    );
                })}
            </MapView>

            {/* Search + filters */}
            <View style={[styles.top, { paddingTop: insets.top + spacing.sm }]} pointerEvents="box-none">
                <View style={styles.searchRow}>
                    <View style={[styles.searchShadow]}>
                        <SearchBar
                            value={query}
                            onChangeText={setQuery}
                            onSubmit={searchPlace}
                            onFocus={() => setSearchFocused(true)}
                            placeholder={t("map.searchPlaceholder")}
                        />
                    </View>
                    {searching && <ActivityIndicator color={colors.primary} />}
                </View>

                {searchFocused && query.trim().length >= 2 && (
                    <View style={styles.suggestions}>
                        <Pressable style={styles.suggestion} onPress={searchPlace}>
                            <Ionicons name="location-outline" size={18} color={colors.primary} />
                            <Text style={styles.suggestionText} numberOfLines={1}>
                                {t("map.goTo", { query: query.trim() })}
                            </Text>
                        </Pressable>
                        {suggestions.map((item) => {
                            const style = MARKER_STYLE[markerKind(item)];
                            const label =
                                item.kind === "post"
                                    ? t("map.suggestionPost", {
                                          type: postTypeLabel(item.post.type),
                                          name:
                                              item.post.animalName ??
                                              speciesLabel(item.post.species),
                                          location: item.post.locationDescription ?? "",
                                      })
                                    : item.organization.name;

                            return (
                                <Pressable
                                    key={item.kind === "post" ? item.post.id : item.organization.id}
                                    style={styles.suggestion}
                                    onPress={() => selectItem(item)}
                                >
                                    <Ionicons name={style.icon} size={18} color={style.color} />
                                    <Text style={styles.suggestionText} numberOfLines={1}>
                                        {label}
                                    </Text>
                                </Pressable>
                            );
                        })}
                    </View>
                )}

                <ScrollView
                    horizontal
                    showsHorizontalScrollIndicator={false}
                    contentContainerStyle={styles.chips}
                    keyboardShouldPersistTaps="handled"
                >
                    <FilterChip
                        label={t("enums.postType.Lost")}
                        icon="alert-circle"
                        color={colors.lost}
                        selected={categories.lost}
                        onPress={() => toggleCategory("lost")}
                    />
                    <FilterChip
                        label={t("enums.postType.Found")}
                        icon="paw"
                        color={colors.found}
                        selected={categories.found}
                        onPress={() => toggleCategory("found")}
                    />
                    <FilterChip
                        label={t("map.ngos")}
                        icon="heart"
                        color={colors.ngo}
                        selected={categories.ngo}
                        onPress={() => toggleCategory("ngo")}
                    />
                    <FilterChip
                        label={t("map.clinics")}
                        icon="medical"
                        color={colors.clinic}
                        selected={categories.clinic}
                        onPress={() => toggleCategory("clinic")}
                    />
                    <FilterChip
                        label={t("filters.title")}
                        icon="options-outline"
                        badge={activeFilters}
                        selected={false}
                        onPress={() => setFiltersOpen(true)}
                    />
                </ScrollView>
            </View>

            {!isDemo && markers.status === "loading" && items.length === 0 && (
                <View style={styles.statusBanner} pointerEvents="none">
                    <ActivityIndicator color={colors.primary} />
                    <Text style={styles.statusText}>{t("map.loading")}</Text>
                </View>
            )}

            {!isDemo && markers.status === "error" && (
                <View style={styles.statusCard}>
                    <ErrorState
                        message={markers.error ?? t("map.loadFailed")}
                        onRetry={markers.retry}
                    />
                </View>
            )}

            {!isDemo && markers.status === "ready" && items.length === 0 && (
                <View style={styles.statusBanner} pointerEvents="none">
                    <EmptyState
                        icon="map-outline"
                        title={t("map.emptyTitle")}
                        message={t("map.emptyMessage")}
                    />
                </View>
            )}

            {/* Locate me */}
            <Pressable
                onPress={locateMe}
                style={[
                    styles.locate,
                    { bottom: previewBottom + spacing.sm + (selection ? previewHeight : 0) },
                ]}
                accessibilityRole="button"
                accessibilityLabel={t("map.showMyLocation")}
            >
                {locating ? (
                    <ActivityIndicator color={colors.primary} />
                ) : (
                    <Ionicons name="locate" size={22} color={colors.primary} />
                )}
            </Pressable>

            {/* Selected marker preview */}
            {(selectedPost || selectedOrganization) && (
                <View
                    style={[styles.preview, { bottom: previewBottom }]}
                    onLayout={(event) =>
                        setPreviewHeight(event.nativeEvent.layout.height)
                    }
                >
                    {selectedPost && (
                        <ReportCard
                            report={selectedPost}
                            onPress={() => router.push(`/report/${selectedPost.id}`)}
                            onToggleSave={() => {
                                void toggleSaved(selectedPost.id, selectedPost.isSaved);
                            }}
                            onImageError={onImageError}
                        />
                    )}
                    {selectedOrganization && (
                        <OrganizationCard
                            organization={selectedOrganization}
                            onPress={() =>
                                router.push(`/organization/${selectedOrganization.id}`)
                            }
                            showDetailsLink
                        />
                    )}
                </View>
            )}

            <FiltersSheet
                visible={filtersOpen}
                value={advanced}
                onApply={(next) => {
                    setAdvanced(next);
                    setSelection(null);
                }}
                onClose={() => setFiltersOpen(false)}
                showLocation={false}
            />
        </View>
    );
}

const styles = StyleSheet.create({
    screen: {
        flex: 1,
        backgroundColor: colors.muted,
    },
    top: {
        position: "absolute",
        top: 0,
        left: 0,
        right: 0,
        gap: spacing.sm,
    },
    searchRow: {
        flexDirection: "row",
        alignItems: "center",
        gap: spacing.sm,
        paddingHorizontal: spacing.lg,
    },
    searchShadow: {
        flex: 1,
        flexDirection: "row",
        borderRadius: radius.md,
        ...shadows.card,
    },
    suggestions: {
        marginHorizontal: spacing.lg,
        backgroundColor: colors.surface,
        borderRadius: radius.md,
        borderWidth: 1,
        borderColor: colors.border,
        overflow: "hidden",
        ...shadows.raised,
    },
    suggestion: {
        flexDirection: "row",
        alignItems: "center",
        gap: spacing.md,
        paddingHorizontal: spacing.lg,
        minHeight: 46,
        borderBottomWidth: StyleSheet.hairlineWidth,
        borderBottomColor: colors.border,
    },
    suggestionText: {
        ...typography.body,
        flex: 1,
        color: colors.text,
    },
    chips: {
        paddingHorizontal: spacing.lg,
        gap: spacing.sm,
    },
    marker: {
        width: 34,
        height: 34,
        borderRadius: 17,
        alignItems: "center",
        justifyContent: "center",
        borderWidth: 3,
        borderColor: colors.white,
        ...shadows.card,
    },
    markerSelected: {
        width: 44,
        height: 44,
        borderRadius: 22,
        borderWidth: 4,
    },
    cluster: {
        alignItems: "center",
        justifyContent: "center",
        backgroundColor: colors.text,
        borderWidth: 3,
        borderColor: colors.white,
    },
    clusterText: {
        color: colors.white,
        fontWeight: "800",
        fontSize: 14,
    },
    locate: {
        position: "absolute",
        right: spacing.lg,
        width: 48,
        height: 48,
        borderRadius: 24,
        alignItems: "center",
        justifyContent: "center",
        backgroundColor: colors.surface,
        ...shadows.raised,
    },
    preview: {
        position: "absolute",
        left: spacing.lg,
        right: spacing.lg,
    },
    statusBanner: {
        position: "absolute",
        left: spacing.lg,
        right: spacing.lg,
        bottom: spacing.xxl,
        alignItems: "center",
        gap: spacing.sm,
        padding: spacing.md,
        borderRadius: radius.md,
        backgroundColor: colors.surface,
        ...shadows.card,
    },
    statusText: {
        ...typography.caption,
        color: colors.secondaryText,
    },
    statusCard: {
        position: "absolute",
        left: spacing.lg,
        right: spacing.lg,
        bottom: spacing.xxl,
        borderRadius: radius.md,
        backgroundColor: colors.surface,
        ...shadows.card,
    },
});
