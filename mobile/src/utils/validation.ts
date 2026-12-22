import type { AnimalSpecies, PostType } from "../types/enums";

export interface ReportFormValues {
    species: AnimalSpecies;
    animalName: string;
    breed: string;
    color: string;
    identifyingDetails: string;
    description: string;
    locationDescription: string;
    latitude: number | null;
    longitude: number | null;
    incidentAt: Date;
}

/**
 * Validation returns codes, not text: the form translates them when rendering
 * (`validation.<code>`), so messages follow the selected language, even after a switch.
 */
export type ReportFormErrorCode =
    | "locationLost"
    | "locationFound"
    | "futureDate"
    | "descriptionTooLong";

export type ReportFormErrors = Partial<
    Record<"locationDescription" | "incidentAt" | "description", ReportFormErrorCode>
>;

export const LIMITS = {
    name: 60,
    short: 120,
    description: 1500,
} as const;

/**
 * Only the location is mandatory (a report without one can't be matched);
 * everything else is optional on purpose.
 */
export function validateReport(
    values: ReportFormValues,
    type: PostType
): ReportFormErrors {
    const errors: ReportFormErrors = {};

    const hasLocation =
        values.locationDescription.trim().length > 0 ||
        (values.latitude !== null && values.longitude !== null);

    if (!hasLocation) {
        errors.locationDescription = type === "Lost" ? "locationLost" : "locationFound";
    }

    if (values.incidentAt.getTime() > Date.now() + 60_000) {
        errors.incidentAt = "futureDate";
    }

    if (values.description.length > LIMITS.description) {
        errors.description = "descriptionTooLong";
    }

    return errors;
}
