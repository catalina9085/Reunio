// Typed wrappers for the backend endpoints. Not used by the screens yet;
// they currently run on mock data (see data/mock.ts and services/mockAI.ts).

import { apiRequest } from "./api";
import type { AnalyzePostResponse } from "../types/ai";
import type { CursorPage } from "../types/common";
import type {
    PostDetails,
    PostSummary,
    PublishPostResponse,
    ReportPostRequest,
    UpdatePostRequest,
} from "../types/posts";
import type { Comment } from "../types/social";

export interface FeedQuery {
    search?: string;
    type?: "Lost" | "Found";
    species?: "Dog" | "Cat" | "Other";
    period?: "Today" | "Last7Days" | "Last30Days";
    location?: string;
    page?: number;
    pageSize?: number;
}

function toQueryString(query: object): string {
    const params = new URLSearchParams();

    for (const [key, value] of Object.entries(query)) {
        if (value !== undefined && value !== null && value !== "") {
            params.append(key, String(value));
        }
    }

    const text = params.toString();
    return text ? `?${text}` : "";
}

export const postsService = {
    feed: (query: FeedQuery = {}) =>
        apiRequest<CursorPage<PostSummary>>(`/api/posts${toQueryString(query)}`),

    details: (id: string) => apiRequest<PostDetails>(`/api/posts/${id}`),

    mine: (page = 1) =>
        apiRequest<CursorPage<PostSummary>>(`/api/posts/mine?page=${page}`),

    saved: (page = 1) =>
        apiRequest<CursorPage<PostSummary>>(`/api/posts/saved?page=${page}`),

    /** Step 2 of the publish flow: send the form (and photos) for AI analysis. */
    analyze: (form: FormData) =>
        apiRequest<AnalyzePostResponse>("/api/posts/analyze", {
            method: "POST",
            body: form,
        }),

    /**
     * Publishes a report. The AI analysis is optional. `form` is multipart/form-data with the report
     * fields, the "photos" parts and `publishId` (see PublishPostRequest); add `ticket` only if the
     * report was analyzed. Match notifications are sent only if the ticket describes exactly this form and
     * these photos; otherwise the report is still published, just without them.
     */
    publish: (form: FormData) =>
        apiRequest<PublishPostResponse>("/api/posts", {
            method: "POST",
            body: form,
        }),

    update: (id: string, request: UpdatePostRequest) =>
        apiRequest<PostDetails>(`/api/posts/${id}`, {
            method: "PUT",
            body: JSON.stringify(request),
        }),

    resolve: (id: string) =>
        apiRequest<void>(`/api/posts/${id}/resolve`, { method: "POST" }),

    save: (id: string) =>
        apiRequest<void>(`/api/posts/${id}/save`, { method: "PUT" }),

    unsave: (id: string) =>
        apiRequest<void>(`/api/posts/${id}/save`, { method: "DELETE" }),

    report: (id: string, request: ReportPostRequest) =>
        apiRequest<void>(`/api/posts/${id}/report`, {
            method: "POST",
            body: JSON.stringify(request),
        }),

    comments: (id: string, page = 1) =>
        apiRequest<CursorPage<Comment>>(
            `/api/posts/${id}/comments?page=${page}`
        ),

    addComment: (id: string, text: string) =>
        apiRequest<Comment>(`/api/posts/${id}/comments`, {
            method: "POST",
            body: JSON.stringify({ text }),
        }),
};
