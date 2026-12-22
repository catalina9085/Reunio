import { Platform } from "react-native";

/** React Native FormData file part. The DOM lib types only know Blob. */
interface NativeFilePart {
    uri: string;
    name: string;
    type: string;
}

export interface ProfileFormInput {
    displayName: string;
    /** Local picker URI. Omit when the current photo is unchanged. */
    photoUri?: string | null;
    photoMimeType?: string | null;
    photoFileName?: string | null;
    removeProfileImage?: boolean;
}

function extensionOf(uri: string): string {
    const clean = uri.split("?")[0] ?? uri;
    const match = /\.([a-zA-Z0-9]+)$/.exec(clean);
    return match?.[1]?.toLowerCase() ?? "jpg";
}

function mimeFromExtension(extension: string): string {
    if (extension === "png") return "image/png";
    if (extension === "webp") return "image/webp";
    return "image/jpeg";
}

function photoFileName(uri: string, givenName?: string | null): string {
    const fromPicker = givenName?.trim();
    if (fromPicker) {
        const extension = extensionOf(fromPicker);
        if (["jpg", "jpeg", "png", "webp"].includes(extension)) {
            return fromPicker;
        }
    }

    const extension = extensionOf(uri);
    const safeExtension = ["jpg", "jpeg", "png", "webp"].includes(extension) ? extension : "jpg";
    return `profile.${safeExtension === "jpeg" ? "jpg" : safeExtension}`;
}

async function appendProfileImage(
    form: FormData,
    uri: string,
    mimeType?: string | null,
    fileName?: string | null
): Promise<void> {
    const name = photoFileName(uri, fileName);
    const type =
        mimeType && ["image/jpeg", "image/png", "image/webp"].includes(mimeType)
            ? mimeType
            : mimeFromExtension(extensionOf(name) === "jpg" ? extensionOf(uri) : extensionOf(name));

    if (Platform.OS === "web") {
        const response = await fetch(uri);
        const blob = await response.blob();
        form.append("profileImage", blob, name);
        return;
    }

    const file: NativeFilePart = { uri, name, type };
    form.append("profileImage", file as unknown as Blob);
}

/**
 * Multipart body for PUT /api/users/me.
 * Fields: `displayName` (required), optional `profileImage` file, optional `removeProfileImage`.
 * Does not set Content-Type. Photo upload and removal must not be sent together.
 */
export async function buildProfileFormData(input: ProfileFormInput): Promise<FormData> {
    if (input.photoUri && input.removeProfileImage) {
        throw new Error("A profile photo upload cannot include removal of the current photo.");
    }

    const form = new FormData();
    form.append("displayName", input.displayName);

    if (input.removeProfileImage) {
        form.append("removeProfileImage", "true");
    }

    if (input.photoUri) {
        await appendProfileImage(form, input.photoUri, input.photoMimeType, input.photoFileName);
    }

    return form;
}
