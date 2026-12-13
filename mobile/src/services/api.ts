import i18n from "../i18n";

const API_BASE_URL = process.env.EXPO_PUBLIC_API_URL;

type TokenProvider = () => Promise<string | null>;

let getAccessToken: TokenProvider = async () => null;

/** The auth layer registers how to obtain the current Azure access token. */
export function registerTokenProvider(provider: TokenProvider) {
    getAccessToken = provider;
}

interface ApiErrorBody {
    message?: string;
    title?: string;
}

export class ApiError extends Error {
    constructor(
        message: string,
        public status: number
    ) {
        super(message);
        this.name = "ApiError";
    }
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

    const response = await fetch(
        `${API_BASE_URL.replace(/\/$/, "")}/${path.replace(/^\//, "")}`,
        {
            ...options,
            headers: {
                Accept: "application/json",
                // For multipart uploads fetch must set the boundary itself.
                ...(isFormData ? {} : { "Content-Type": "application/json" }),
                ...(token ? { Authorization: `Bearer ${token}` } : {}),
                ...options.headers,
            },
        }
    );

    if (!response.ok) {
        let message = i18n.t("errors.requestFailed", { status: response.status });

        try {
            const body = (await response.json()) as ApiErrorBody;
            message = body.message ?? body.title ?? message;
        } catch {
            // The response had no JSON body.
        }

        throw new ApiError(message, response.status);
    }

    if (response.status === 204) {
        return undefined as T;
    }

    return (await response.json()) as T;
}
