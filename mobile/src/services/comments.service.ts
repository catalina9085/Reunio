// Typed wrappers for the backend comment endpoints.

import { apiRequest, toQueryString } from "./api";
import type { CursorPage, CursorQuery } from "../types/common";
import type { Comment, CreateCommentRequest } from "../types/social";

export const commentsService = {
    list: (postId: string, query: CursorQuery = {}) =>
        apiRequest<CursorPage<Comment>>(
            `/api/posts/${postId}/comments${toQueryString(query)}`
        ),

    create: (postId: string, request: CreateCommentRequest) =>
        apiRequest<Comment>(`/api/posts/${postId}/comments`, {
            method: "POST",
            body: JSON.stringify(request),
        }),
};
