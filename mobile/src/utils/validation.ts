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
    photos?: string[];
}

/**
 * Validation returns codes, not text: the form translates them when rendering
 * (`validation.<code>`), so messages follow the selected language, even after a switch.
 */
export type ReportFormErrorCode =
    | "locationLost"
    | "locationFound"
    | "coordinatesRequired"
    | "photosRequired"
    | "futureDate"
    | "descriptionTooLong"
    | "identifyingTooLong"
    | "locationTooLong";

export type ReportFormErrors = Partial<
    Record<
        | "locationDescription"
        | "incidentAt"
        | "description"
        | "photos"
        | "identifyingDetails",
        ReportFormErrorCode
    >
>;

export const LIMITS = {
    name: 60,
    short: 120,
    description: 1500,
    identifyingDetails: 1500,
    locationDescription: 200,
    photos: 4,
    ticket: 16384,
    displayNameMin: 2,
    displayName: 100,
    profilePhotoBytes: 8 * 1024 * 1024,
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

/**
 * Extra checks that the API enforces on analyze and publish. Demo mode keeps
 * the looser `validateReport` rules so the mock flow is unchanged.
 */
export function validateReportForApi(
    values: ReportFormValues,
    type: PostType
): ReportFormErrors {
    const errors = validateReport(values, type);

    if (values.latitude === null || values.longitude === null) {
        errors.locationDescription = "coordinatesRequired";
    }

    if (values.locationDescription.length > LIMITS.locationDescription) {
        errors.locationDescription = "locationTooLong";
    }

    const identifying = [values.color.trim(), values.identifyingDetails.trim()]
        .filter(Boolean)
        .join("\n");

    if (identifying.length > LIMITS.identifyingDetails) {
        errors.identifyingDetails = "identifyingTooLong";
    }

    if (!values.photos || values.photos.length === 0) {
        errors.photos = "photosRequired";
    }

    return errors;
}

/** Matches `PostFormRules.FutureTolerance` on the backend. */
const API_FUTURE_TOLERANCE_MS = 2 * 60_000;

/**
 * Checks for PUT /api/posts/{id}. Photos are not part of that request.
 * Coordinates are required; colour is merged into identifying details.
 */
export function validateReportForApiEdit(
    values: ReportFormValues,
    _type: PostType
): ReportFormErrors {
    const errors: ReportFormErrors = {};

    if (values.latitude === null || values.longitude === null) {
        errors.locationDescription = "coordinatesRequired";
    }

    if (values.locationDescription.length > LIMITS.locationDescription) {
        errors.locationDescription = "locationTooLong";
    }

    if (values.incidentAt.getTime() > Date.now() + API_FUTURE_TOLERANCE_MS) {
        errors.incidentAt = "futureDate";
    }

    if (values.description.length > LIMITS.description) {
        errors.description = "descriptionTooLong";
    }

    const identifying = [values.color.trim(), values.identifyingDetails.trim()]
        .filter(Boolean)
        .join("\n");

    if (identifying.length > LIMITS.identifyingDetails) {
        errors.identifyingDetails = "identifyingTooLong";
    }

    return errors;
}
