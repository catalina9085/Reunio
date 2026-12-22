import type { UserSummary } from "../types/posts";

/** Deleted accounts keep an English stored name; the UI uses `isDeleted` for a localized label. */
export function authorDisplayName(
    author: Pick<UserSummary, "displayName" | "isDeleted">,
    deletedLabel: string
): string {
    return author.isDeleted ? deletedLabel : author.displayName;
}
