/** Mirrors CursorQueryDto. The cursor is opaque; pass back `nextCursor` from the previous page. */
export interface CursorQuery {
    cursor?: string | null;
    /** 1–50. Backend default is 20. */
    limit?: number;
}

/** Mirrors CursorPageDto<T>. `nextCursor` is null on the last page. */
export interface CursorPage<T> {
    items: T[];
    nextCursor: string | null;
}
