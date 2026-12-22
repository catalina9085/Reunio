// Typed wrappers for the backend post endpoints. Not used by the screens yet;
// they currently run on mock data (see data/mock.ts and services/mockAI.ts).

import { apiRequest, toQueryString } from "./api";
import type { AnalyzePostResponse } from "../types/ai";
import type { CursorPage, CursorQuery } from "../types/common";
import type {
    PostDetails,
    PostFeedQuery,
    PostSummary,
    PublishPostResponse,
    ReportPostRequest,
    UpdatePostRequest,
} from "../types/posts";

export const postsService = {
    feed: (query: PostFeedQuery = {}) =>
        apiRequest<CursorPage<PostSummary>>(`/api/posts${toQueryString(query)}`),

    details: (id: string) => apiRequest<PostDetails>(`/api/posts/${id}`),

    mine: (query: CursorQuery = {}) =>
        apiRequest<CursorPage<PostSummary>>(`/api/posts/mine${toQueryString(query)}`),

    saved: (query: CursorQuery = {}) =>
        apiRequest<CursorPage<PostSummary>>(`/api/posts/saved${toQueryString(query)}`),

    /**
     * Step 1 of the publish flow: multipart/form-data with the report fields and `photos` file parts
     * (at least one). Publishes nothing; returns a signed ticket. `Accept-Language` selects AI prose.
     */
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
};
