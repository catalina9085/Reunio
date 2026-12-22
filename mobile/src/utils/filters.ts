import type { AnimalSpecies, DatePeriod, PostType } from "../types/enums";
import type { AppPostSummary } from "../types/ui";

export interface AdvancedFilters {
    period: DatePeriod | null;
    species: AnimalSpecies | null;
    location: string;
}

export const EMPTY_ADVANCED_FILTERS: AdvancedFilters = {
    period: null,
    species: null,
    location: "",
};

export type TypeFilter = "All" | PostType;

export interface FeedFilters extends AdvancedFilters {
    search: string;
    type: TypeFilter;
}

export function countActiveAdvancedFilters(filters: AdvancedFilters): number {
    return (
        (filters.period ? 1 : 0) +
        (filters.species ? 1 : 0) +
        (filters.location.trim() ? 1 : 0)
    );
}

const PERIOD_DAYS: Record<DatePeriod, number> = {
    Today: 1,
    Last7Days: 7,
    Last30Days: 30,
};

function matchesPeriod(post: AppPostSummary, period: DatePeriod): boolean {
    const reference = post.incidentAt ?? post.createdAt;
    const ageMs = Date.now() - new Date(reference).getTime();
    return ageMs <= PERIOD_DAYS[period] * 24 * 60 * 60 * 1000;
}

/** Filters a list of posts. Used by the feed, map and any other post list. */
export function filterPosts(
    posts: AppPostSummary[],
    filters: FeedFilters
): AppPostSummary[] {
    const query = filters.search.trim().toLowerCase();
    const location = filters.location.trim().toLowerCase();

    return posts.filter((post) => {
        if (filters.type !== "All" && post.type !== filters.type) return false;
        if (filters.species && post.species !== filters.species) return false;
        if (filters.period && !matchesPeriod(post, filters.period)) return false;

        if (
            location &&
            !(post.locationDescription ?? "").toLowerCase().includes(location)
        ) {
            return false;
        }

        if (query) {
            const searchable = [
                post.animalName,
                post.species,
                post.breed,
                post.shortDescription,
                post.locationDescription,
            ]
                .filter(Boolean)
                .join(" ")
                .toLowerCase();

            if (!searchable.includes(query)) return false;
        }

        return true;
    });
}

export function sortNewestFirst<T extends { createdAt: string }>(
    items: T[]
): T[] {
    return [...items].sort(
        (a, b) =>
            new Date(b.createdAt).getTime() - new Date(a.createdAt).getTime()
    );
}
