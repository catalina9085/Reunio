import type { TFunction } from "i18next";

import { localeFor } from "../i18n";
import type { AnimalSpecies, OrganizationType, PostType } from "../types/enums";

/**
 * Locale-aware formatting. All of it is created from the selected language through
 * `createFormatters`; components get it from the `useFormat()` hook, so they re-render
 * (and the output follows the language) the moment the language changes.
 *
 * Date/time shapes are unchanged: only the locale used by Intl and the translated words differ.
 * English keeps `en-GB`, Romanian uses `ro-RO` (see `localeFor`).
 */

const DATE_OPTIONS: Intl.DateTimeFormatOptions = {
    day: "numeric",
    month: "short",
    year: "numeric",
};

const TIME_OPTIONS: Intl.DateTimeFormatOptions = {
    hour: "2-digit",
    minute: "2-digit",
};

const OPENING_HOURS_TOKENS = ["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun", "Daily"] as const;

export function createFormatters(language: string, t: TFunction) {
    const locale = localeFor(language);

    const formatDate = (iso: string): string =>
        new Date(iso).toLocaleDateString(locale, DATE_OPTIONS);

    const formatTime = (iso: string): string =>
        new Date(iso).toLocaleTimeString(locale, TIME_OPTIONS);

    const formatDateTime = (iso: string): string =>
        t("time.dateTimeAt", { date: formatDate(iso), time: formatTime(iso) });

    const timeAgo = (iso: string): string => {
        const seconds = Math.max(
            0,
            Math.floor((Date.now() - new Date(iso).getTime()) / 1000)
        );

        if (seconds < 60) return t("time.justNow");

        const minutes = Math.floor(seconds / 60);
        if (minutes < 60) return t("time.minutesAgo", { minutes });

        const hours = Math.floor(minutes / 60);
        if (hours < 24) return t("time.hoursAgo", { hours });

        const days = Math.floor(hours / 24);
        if (days < 7) return t("time.daysAgo", { count: days });

        return formatDate(iso);
    };

    const speciesLabel = (species: AnimalSpecies): string => t(`enums.species.${species}`);

    const speciesLabelLower = (species: AnimalSpecies): string =>
        t(`enums.speciesLower.${species}`);

    const postTypeLabel = (type: PostType): string => t(`enums.postType.${type}`);

    const organizationTypeLabel = (type: OrganizationType): string =>
        t(`enums.organizationType.${type}`);

    const formatDistance = (km: number | null | undefined): string | null => {
        if (km === null || km === undefined) return null;

        if (km < 1) {
            const meters = new Intl.NumberFormat(locale, { maximumFractionDigits: 0 }).format(
                Math.round(km * 1000)
            );
            return t("time.distanceAway", { distance: t("time.meters", { value: meters }) });
        }

        const value = new Intl.NumberFormat(locale, {
            minimumFractionDigits: km < 10 ? 1 : 0,
            maximumFractionDigits: km < 10 ? 1 : 0,
        }).format(km < 10 ? km : Math.round(km));

        return t("time.distanceAway", { distance: t("time.kilometers", { value }) });
    };

    /**
     * Opening hours are seed/mock data written with English day tokens ("Mon–Fri 09:00–19:00").
     * Only those known tokens are translated; times and any other text are left untouched.
     */
    const openingHours = (text: string): string => {
        let result = text.replace(
            new RegExp(`\\b(${OPENING_HOURS_TOKENS.join("|")})\\b`, "g"),
            (token) => t(`openingHours.${token}`)
        );

        result = result.replace(/\bOpen 24\/7\b/g, t("openingHours.open24"));

        return result;
    };

    return {
        formatDate,
        formatTime,
        formatDateTime,
        timeAgo,
        speciesLabel,
        speciesLabelLower,
        postTypeLabel,
        organizationTypeLabel,
        formatDistance,
        openingHours,
    };
}

export type Formatters = ReturnType<typeof createFormatters>;

export function initials(name: string): string {
    const parts = name.trim().split(/\s+/).filter(Boolean);
    if (parts.length === 0) return "?";
    if (parts.length === 1) return parts[0].slice(0, 1).toUpperCase();
    return (parts[0][0] + parts[parts.length - 1][0]).toUpperCase();
}

export function truncate(text: string, max: number): string {
    return text.length <= max ? text : `${text.slice(0, max - 1).trimEnd()}…`;
}
