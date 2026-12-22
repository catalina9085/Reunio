import i18n, { currentLanguage } from "../i18n";

const API_BASE_URL = process.env.EXPO_PUBLIC_API_URL;

type TokenProvider = () => Promise<string | null>;

let getAccessToken: TokenProvider = async () => null;

/** The auth layer registers how to obtain the current Azure access token. */
export function registerTokenProvider(provider: TokenProvider) {
    getAccessToken = provider;
}

/** ASP.NET Problem Details, including the ValidationProblemDetails `errors` map. */
interface ProblemDetailsBody {
    title?: string;
    detail?: string;
    status?: number;
    errors?: Record<string, string[] | string>;
    message?: string;
}

export class ApiError extends Error {
    constructor(
        message: string,
        public status: number,
        public title: string | null = null,
        public detail: string | null = null,
        public errors: Record<string, string[]> | null = null
    ) {
        super(message);
        this.name = "ApiError";
    }
}

function normalizeFieldErrors(
    errors: ProblemDetailsBody["errors"]
): Record<string, string[]> | null {
    if (!errors || typeof errors !== "object") return null;

    const normalized: Record<string, string[]> = {};

    for (const [field, value] of Object.entries(errors)) {
        if (Array.isArray(value)) {
            const messages = value.filter((item): item is string => typeof item === "string" && item.trim() !== "");
            if (messages.length > 0) normalized[field] = messages;
        } else if (typeof value === "string" && value.trim() !== "") {
            normalized[field] = [value];
        }
    }

    return Object.keys(normalized).length > 0 ? normalized : null;
}

function flattenFieldErrors(errors: Record<string, string[]> | null): string | null {
    if (!errors) return null;

    const messages = Object.values(errors).flat();
    return messages.length > 0 ? messages.join(" ") : null;
}

function messageFromProblemDetails(
    body: ProblemDetailsBody,
    fallback: string
): { message: string; title: string | null; detail: string | null; errors: Record<string, string[]> | null } {
    const title = typeof body.title === "string" && body.title.trim() !== "" ? body.title : null;
    const detail = typeof body.detail === "string" && body.detail.trim() !== "" ? body.detail : null;
    const errors = normalizeFieldErrors(body.errors);
    const fieldMessage = flattenFieldErrors(errors);
    const legacyMessage =
        typeof body.message === "string" && body.message.trim() !== "" ? body.message : null;

    return {
        message: detail ?? fieldMessage ?? title ?? legacyMessage ?? fallback,
        title,
        detail,
        errors,
    };
}

function headersToRecord(headers: HeadersInit | undefined): Record<string, string> {
    if (!headers) return {};

    if (headers instanceof Headers) {
        const record: Record<string, string> = {};
        headers.forEach((value, key) => {
            record[key] = value;
        });
        return record;
    }

    if (Array.isArray(headers)) {
        return Object.fromEntries(headers);
    }

    return { ...(headers as Record<string, string>) };
}

function withoutContentType(headers: Record<string, string>): Record<string, string> {
    const next: Record<string, string> = {};

    for (const [key, value] of Object.entries(headers)) {
        if (key.toLowerCase() !== "content-type") {
            next[key] = value;
        }
    }

    return next;
}

export async function apiRequest<T>(
    path: string,
    options: RequestInit = {}
): Promise<T> {
    if (!API_BASE_URL) {
        throw new Error(i18n.t("errors.backendMissing"));
    }

    const token = await getAccessToken();
    const isFormData = options.body instanceof FormData;
    const callerHeaders = headersToRecord(options.headers);

    const headers: Record<string, string> = {
        Accept: "application/json",
        "Accept-Language": currentLanguage(),
        // For multipart uploads fetch must set the boundary itself.
        ...(isFormData ? {} : { "Content-Type": "application/json" }),
        ...(token ? { Authorization: `Bearer ${token}` } : {}),
        ...callerHeaders,
    };

    const response = await fetch(
        `${API_BASE_URL.replace(/\/$/, "")}/${path.replace(/^\//, "")}`,
        {
            ...options,
            headers: isFormData ? withoutContentType(headers) : headers,
        }
    );

    if (!response.ok) {
        const fallback = i18n.t("errors.requestFailed", { status: response.status });
        let parsed = {
            message: fallback,
            title: null as string | null,
            detail: null as string | null,
            errors: null as Record<string, string[]> | null,
        };

        try {
            const body = (await response.json()) as ProblemDetailsBody;
            parsed = messageFromProblemDetails(body, fallback);
        } catch {
            // The response had no JSON body.
        }

        throw new ApiError(parsed.message, response.status, parsed.title, parsed.detail, parsed.errors);
    }

    if (response.status === 204) {
        return undefined as T;
    }

    return (await response.json()) as T;
}

/**
 * Builds a query string from optional parameters. Omits `undefined`, `null` and `""`.
 * Boolean `false` and numeric `0` are kept, because map flags and coordinates need them.
 */
export function toQueryString(query: object): string {
    const params = new URLSearchParams();

    for (const [key, value] of Object.entries(query)) {
        if (value === undefined || value === null || value === "") continue;
        params.append(key, String(value));
    }

    const text = params.toString();
    return text ? `?${text}` : "";
}
