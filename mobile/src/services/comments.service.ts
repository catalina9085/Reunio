// Typed wrappers for the backend comment endpoints. Not used by the screens yet.

import { apiRequest, toQueryString } from "./api";
import type { CursorPage, CursorQuery } from "../types/common";
import type { Comment, CreateCommentRequest } from "../types/social";

export const commentsService = {
    list: (postId: string, query: CursorQuery = {}) =>
        apiRequest<CursorPage<Comment>>(
            `/api/posts/${postId}/comments${toQueryString(query)}`
        ),

    add: (postId: string, request: CreateCommentRequest) =>
        apiRequest<Comment>(`/api/posts/${postId}/comments`, {
            method: "POST",
            body: JSON.stringify(request),
        }),
};
