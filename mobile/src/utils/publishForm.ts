import { Platform } from "react-native";
import * as Crypto from "expo-crypto";

import i18n from "../i18n";
import type { AnimalSpecies, PostType } from "../types/enums";
import type { AnalyzePostRequest } from "../types/posts";
import { LIMITS } from "./validation";

/** Fields needed to build analyze/publish multipart bodies. */
export interface PublishFormDraft {
    type: PostType;
    photos: string[];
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
    isLocationApproximate: boolean;
}

const orNull = (value: string) => value.trim() || null;

/** React Native FormData file part. The DOM lib types only know Blob. */
interface NativeFilePart {
    uri: string;
    name: string;
    type: string;
}

export function createPublishId(): string {
    return Crypto.randomUUID();
}

/**
 * Colour is a UI field. The API stores it in identifyingDetails.
 * Both values are kept; nothing the user typed is dropped.
 */
export function mergeIdentifyingDetails(
    color: string,
    identifyingDetails: string
): string | null {
    const colour = color.trim();
    const details = identifyingDetails.trim();

    if (colour && details) return `${colour}\n${details}`;
    return colour || details || null;
}

export function toAnalyzePostRequest(draft: PublishFormDraft): AnalyzePostRequest {
    if (draft.latitude === null || draft.longitude === null) {
        throw new Error(i18n.t("validation.coordinatesRequired"));
    }

    return {
        type: draft.type,
        species: draft.species,
        animalName: draft.type === "Lost" ? orNull(draft.animalName) : null,
        breed: orNull(draft.breed),
        identifyingDetails: mergeIdentifyingDetails(draft.color, draft.identifyingDetails),
        description: orNull(draft.description),
        latitude: draft.latitude,
        longitude: draft.longitude,
        locationDescription: orNull(draft.locationDescription),
        incidentAt: draft.incidentAt.toISOString(),
        isLocationApproximate: draft.isLocationApproximate,
    };
}

function appendField(form: FormData, name: string, value: string | number | boolean | null | undefined) {
    if (value === undefined || value === null || value === "") return;
    form.append(name, String(value));
}

function extensionOf(uri: string): string {
    const clean = uri.split("?")[0] ?? uri;
    const match = /\.([a-zA-Z0-9]+)$/.exec(clean);
    return match?.[1]?.toLowerCase() ?? "jpg";
}

function mimeFromExtension(extension: string): string {
    if (extension === "png") return "image/png";
    if (extension === "webp") return "image/webp";
    if (extension === "jpg" || extension === "jpeg") return "image/jpeg";
    return "image/jpeg";
}

function photoFileName(uri: string, index: number): string {
    const extension = extensionOf(uri);
    const safeExtension = ["jpg", "jpeg", "png", "webp"].includes(extension) ? extension : "jpg";
    return `photo-${index + 1}.${safeExtension === "jpeg" ? "jpg" : safeExtension}`;
}

async function appendPhoto(form: FormData, uri: string, index: number): Promise<void> {
    const name = photoFileName(uri, index);
    const type = mimeFromExtension(extensionOf(uri));

    if (Platform.OS === "web") {
        const response = await fetch(uri);
        const blob = await response.blob();
        form.append("photos", blob, name);
        return;
    }

    const file: NativeFilePart = { uri, name, type };
    form.append("photos", file as unknown as Blob);
}

function appendAnalyzeFields(form: FormData, request: AnalyzePostRequest) {
    appendField(form, "type", request.type);
    appendField(form, "species", request.species);
    appendField(form, "animalName", request.animalName);
    appendField(form, "breed", request.breed);
    appendField(form, "identifyingDetails", request.identifyingDetails);
    appendField(form, "description", request.description);
    appendField(form, "latitude", request.latitude);
    appendField(form, "longitude", request.longitude);
    appendField(form, "locationDescription", request.locationDescription);
    appendField(form, "incidentAt", request.incidentAt);
    appendField(form, "isLocationApproximate", request.isLocationApproximate ?? false);
}

async function appendPhotos(form: FormData, photos: string[]): Promise<void> {
    for (const [index, uri] of photos.entries()) {
        await appendPhoto(form, uri, index);
    }
}

/** Multipart body for POST /api/posts/analyze. Does not set Content-Type. */
export async function buildAnalyzeFormData(draft: PublishFormDraft): Promise<FormData> {
    const form = new FormData();
    appendAnalyzeFields(form, toAnalyzePostRequest(draft));
    await appendPhotos(form, draft.photos);
    return form;
}

/**
 * Multipart body for POST /api/posts. `ticket` is omitted unless it is still
 * bound to this exact draft and has not expired.
 */
export async function buildPublishFormData(
    draft: PublishFormDraft,
    publishId: string,
    ticket: string | null
): Promise<FormData> {
    const form = new FormData();
    appendAnalyzeFields(form, toAnalyzePostRequest(draft));
    appendField(form, "publishId", publishId);
    appendField(form, "ticket", ticket);
    await appendPhotos(form, draft.photos);
    return form;
}

export function isTicketUsable(
    ticket: string | null,
    expiresAt: string | null,
    analyzedSignature: string | null,
    currentSignature: string
): boolean {
    if (!ticket || !expiresAt || !analyzedSignature) return false;
    if (analyzedSignature !== currentSignature) return false;
    if (ticket.length > LIMITS.ticket) return false;

    const expiry = Date.parse(expiresAt);
    return Number.isFinite(expiry) && expiry > Date.now();
}
