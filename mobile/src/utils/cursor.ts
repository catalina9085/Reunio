/** Appends a page without repeating ids already on screen. */
export function appendUniqueById<T extends { id: string }>(
    current: T[],
    incoming: T[]
): T[] {
    if (incoming.length === 0) return current;

    const seen = new Set(current.map((item) => item.id));
    const next = [...current];

    for (const item of incoming) {
        if (seen.has(item.id)) continue;
        seen.add(item.id);
        next.push(item);
    }

    return next;
}

export function errorMessage(caught: unknown, fallback: string): string {
    return caught instanceof Error && caught.message.trim() !== ""
        ? caught.message
        : fallback;
}

export function isAbortError(caught: unknown): boolean {
    return caught instanceof Error && caught.name === "AbortError";
}

/** Drops later items that repeat an id already seen. */
export function uniqueById<T extends { id: string }>(items: T[]): T[] {
    return appendUniqueById([], items);
}
