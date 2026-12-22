import {
    createContext,
    useCallback,
    useContext,
    useMemo,
    useState,
    type ReactNode,
} from "react";

import { initialComments, initialPosts } from "../data/mock";
import i18n from "../i18n";
import type { ReportPostRequest } from "../types/posts";
import type { Comment } from "../types/social";
import type { AppPostDetails, AppUpdatePostRequest } from "../types/ui";
import { sortNewestFirst } from "../utils/filters";
import { truncate } from "../utils/format";
import { useAuth } from "./AuthContext";

interface ReportsContextValue {
    /** All reports, newest first. */
    posts: AppPostDetails[];
    getPost: (id: string) => AppPostDetails | undefined;
    toggleSaved: (id: string) => void;
    resolvePost: (id: string) => void;
    updatePost: (id: string, patch: AppUpdatePostRequest) => void;
    addPost: (post: AppPostDetails) => void;
    getComments: (postId: string) => Comment[];
    addComment: (postId: string, text: string) => Promise<Comment>;
    reportPost: (id: string, request: ReportPostRequest) => Promise<void>;
}

const ReportsContext = createContext<ReportsContextValue | null>(null);

const wait = (ms: number) => new Promise((resolve) => setTimeout(resolve, ms));

export function ReportsProvider({ children }: { children: ReactNode }) {
    const { user } = useAuth();
    const [rawPosts, setRawPosts] = useState<AppPostDetails[]>(initialPosts);
    const [comments, setComments] = useState<Comment[]>(initialComments);

    const posts = useMemo(() => {
        const counts = new Map<string, number>();
        for (const comment of comments) {
            counts.set(comment.postId, (counts.get(comment.postId) ?? 0) + 1);
        }

        return sortNewestFirst(
            rawPosts.map((post) => ({
                ...post,
                isOwner: !!user && post.author.id === user.id,
                commentCount: counts.get(post.id) ?? 0,
            }))
        );
    }, [rawPosts, comments, user]);

    const getPost = useCallback(
        (id: string) => posts.find((post) => post.id === id),
        [posts]
    );

    const patchPost = useCallback(
        (id: string, patch: (post: AppPostDetails) => AppPostDetails) => {
            setRawPosts((current) =>
                current.map((post) => (post.id === id ? patch(post) : post))
            );
        },
        []
    );

    const toggleSaved = useCallback(
        (id: string) => patchPost(id, (post) => ({ ...post, isSaved: !post.isSaved })),
        [patchPost]
    );

    const resolvePost = useCallback(
        (id: string) =>
            patchPost(id, (post) => ({
                ...post,
                status: "Resolved",
                resolvedAt: new Date().toISOString(),
            })),
        [patchPost]
    );

    const updatePost = useCallback(
        (id: string, patch: AppUpdatePostRequest) =>
            patchPost(id, (post) => ({
                ...post,
                ...patch,
                shortDescription: truncate(patch.description ?? "", 140),
                updatedAt: new Date().toISOString(),
            })),
        [patchPost]
    );

    const addPost = useCallback((post: AppPostDetails) => {
        setRawPosts((current) => [post, ...current]);
    }, []);

    const getComments = useCallback(
        (postId: string) =>
            comments
                .filter((comment) => comment.postId === postId)
                .sort(
                    (a, b) =>
                        new Date(a.createdAt).getTime() -
                        new Date(b.createdAt).getTime()
                ),
        [comments]
    );

    const addComment = useCallback(
        async (postId: string, text: string) => {
            if (!user) throw new Error(i18n.t("errors.signInRequiredComment"));

            await wait(700);

            const comment: Comment = {
                id: `c-${Date.now()}`,
                postId,
                author: {
                    id: user.id,
                    displayName: user.displayName,
                    profileImageUrl: user.profileImageUrl,
                    isDeleted: false,
                },
                text: text.trim(),
                createdAt: new Date().toISOString(),
            };

            setComments((current) => [...current, comment]);
            return comment;
        },
        [user]
    );

    const reportPost = useCallback(async () => {
        await wait(500);
    }, []);

    const value = useMemo(
        () => ({
            posts,
            getPost,
            toggleSaved,
            resolvePost,
            updatePost,
            addPost,
            getComments,
            addComment,
            reportPost,
        }),
        [
            posts,
            getPost,
            toggleSaved,
            resolvePost,
            updatePost,
            addPost,
            getComments,
            addComment,
            reportPost,
        ]
    );

    return (
        <ReportsContext.Provider value={value}>
            {children}
        </ReportsContext.Provider>
    );
}

export function useReports(): ReportsContextValue {
    const context = useContext(ReportsContext);
    if (!context) throw new Error("useReports must be used inside ReportsProvider");
    return context;
}
