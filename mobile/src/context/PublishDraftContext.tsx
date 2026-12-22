import {
    createContext,
    useCallback,
    useContext,
    useEffect,
    useMemo,
    useRef,
    useState,
    type ReactNode,
} from "react";

import i18n from "../i18n";
import { mockAnalyze } from "../services/mockAI";
import { postsService } from "../services/posts.service";
import type { AnalyzePostResponse } from "../types/ai";
import type { AnimalSpecies, PostType } from "../types/enums";
import type { AppAnalyzePostResponse, AppPostDetails } from "../types/ui";
import { errorMessage } from "../utils/cursor";
import { truncate } from "../utils/format";
import {
    buildAnalyzeFormData,
    buildPublishFormData,
    createPublishId,
    isTicketUsable,
} from "../utils/publishForm";
import { useAuth, useIsDemoSession } from "./AuthContext";
import { usePostSync } from "./PostSyncContext";
import { useReports } from "./ReportsContext";

export interface ReportDraft {
    type: PostType;
    photos: string[];
    species: AnimalSpecies;
    animalName: string;
    breed: string;
    color: string;
    identifyingDetails: string;
    description: string;
    locationDescription: string;
    latitude: number | null;
    longitude: number | null;
    incidentAt: Date;
    isLocationApproximate: boolean;
}

export type AnalysisStatus = "idle" | "analyzing" | "ready" | "error";

export type DraftAnalysis =
    | { source: "demo"; result: AppAnalyzePostResponse }
    | { source: "api"; result: AnalyzePostResponse };

interface DraftContextValue {
    draft: ReportDraft | null;
    analysis: DraftAnalysis | null;
    status: AnalysisStatus;
    analysisError: string | null;
    /** Starts a new draft, or keeps the existing one when it has the same type. */
    beginDraft: (type: PostType) => void;
    updateDraft: (patch: Partial<ReportDraft>) => void;
    /** Runs (or re-uses) the AI analysis for the current draft. */
    analyze: () => Promise<void>;
    publish: () => Promise<string>;
    discardDraft: () => void;
}

const DraftContext = createContext<DraftContextValue | null>(null);

function emptyDraft(type: PostType): ReportDraft {
    return {
        type,
        photos: [],
        species: "Dog",
        animalName: "",
        breed: "",
        color: "",
        identifyingDetails: "",
        description: "",
        locationDescription: "",
        latitude: null,
        longitude: null,
        incidentAt: new Date(),
        isLocationApproximate: false,
    };
}

/** Anything that changes the AI result is part of the signature. */
function signature(draft: ReportDraft): string {
    return JSON.stringify({
        ...draft,
        incidentAt: draft.incidentAt.toISOString(),
    });
}

const orNull = (value: string) => value.trim() || null;

function ticketFrom(analysis: DraftAnalysis | null): {
    ticket: string | null;
    expiresAt: string | null;
} {
    if (analysis?.source !== "api") return { ticket: null, expiresAt: null };
    return {
        ticket: analysis.result.ticket || null,
        expiresAt: analysis.result.expiresAt || null,
    };
}

export function PublishDraftProvider({ children }: { children: ReactNode }) {
    const { user } = useAuth();
    const isDemo = useIsDemoSession();
    const { posts, addPost } = useReports();
    const { invalidateLists } = usePostSync();

    const [draft, setDraft] = useState<ReportDraft | null>(null);
    const [analysis, setAnalysis] = useState<DraftAnalysis | null>(null);
    const [status, setStatus] = useState<AnalysisStatus>("idle");
    const [analysisError, setAnalysisError] = useState<string | null>(null);

    const draftRef = useRef<ReportDraft | null>(null);
    const analysisRef = useRef<DraftAnalysis | null>(null);
    const analyzedSignature = useRef<string | null>(null);
    const analysisRequestId = useRef(0);
    const publishIdRef = useRef<string | null>(null);
    const publishingRef = useRef(false);
    const sessionKey = user ? `${user.id}:${isDemo ? "demo" : "api"}` : "";
    const sessionKeyRef = useRef(sessionKey);

    useEffect(() => {
        draftRef.current = draft;
    }, [draft]);

    useEffect(() => {
        analysisRef.current = analysis;
    }, [analysis]);

    const clearAnalysis = useCallback(() => {
        analysisRequestId.current += 1;
        analyzedSignature.current = null;
        analysisRef.current = null;
        setAnalysis(null);
        setStatus("idle");
        setAnalysisError(null);
    }, []);

    const discardDraft = useCallback(() => {
        draftRef.current = null;
        publishIdRef.current = null;
        publishingRef.current = false;
        setDraft(null);
        clearAnalysis();
    }, [clearAnalysis]);

    useEffect(() => {
        if (sessionKeyRef.current === sessionKey) return;
        sessionKeyRef.current = sessionKey;
        analysisRequestId.current += 1;
        discardDraft();
    }, [discardDraft, sessionKey]);

    const beginDraft = useCallback(
        (type: PostType) => {
            // Same type: resume the unfinished draft. Otherwise start fresh.
            if (draft?.type === type) return;

            const next = emptyDraft(type);
            draftRef.current = next;
            publishIdRef.current = createPublishId();
            publishingRef.current = false;
            setDraft(next);
            clearAnalysis();
        },
        [clearAnalysis, draft?.type]
    );

    const updateDraft = useCallback(
        (patch: Partial<ReportDraft>) => {
            const current = draftRef.current;
            if (!current) return;

            const next = { ...current, ...patch };
            draftRef.current = next;
            setDraft(next);

            if (
                analyzedSignature.current &&
                analyzedSignature.current !== signature(next)
            ) {
                clearAnalysis();
            }
        },
        [clearAnalysis]
    );

    const analyze = useCallback(async () => {
        const currentDraft = draftRef.current;
        if (!currentDraft) return;

        const currentSignature = signature(currentDraft);
        const currentTicket = ticketFrom(analysisRef.current);
        const ticketStillValid =
            analysisRef.current?.source !== "api" ||
            isTicketUsable(
                currentTicket.ticket,
                currentTicket.expiresAt,
                analyzedSignature.current,
                currentSignature
            );

        // Same draft as last time (e.g. the user came back from a match
        // they opened): keep the existing results.
        if (
            analyzedSignature.current === currentSignature &&
            ticketStillValid &&
            (status === "ready" || status === "analyzing")
        ) {
            return;
        }

        const requestId = ++analysisRequestId.current;
        analyzedSignature.current = currentSignature;
        setStatus("analyzing");
        setAnalysis(null);
        analysisRef.current = null;
        setAnalysisError(null);

        try {
            if (isDemo) {
                const result = await mockAnalyze(
                    {
                        type: currentDraft.type,
                        species: currentDraft.species,
                        breed: orNull(currentDraft.breed),
                        color: orNull(currentDraft.color),
                        identifyingDetails: orNull(currentDraft.identifyingDetails),
                        description: orNull(currentDraft.description),
                        latitude: currentDraft.latitude,
                        longitude: currentDraft.longitude,
                        incidentAt: currentDraft.incidentAt.toISOString(),
                        hasPhoto: currentDraft.photos.length > 0,
                    },
                    posts
                );

                if (
                    requestId !== analysisRequestId.current ||
                    analyzedSignature.current !== currentSignature
                ) {
                    return;
                }

                const nextAnalysis: DraftAnalysis = { source: "demo", result };
                analysisRef.current = nextAnalysis;
                setAnalysis(nextAnalysis);
                setStatus("ready");
                return;
            }

            const form = await buildAnalyzeFormData(currentDraft);
            const result = await postsService.analyze(form);

            if (
                requestId !== analysisRequestId.current ||
                analyzedSignature.current !== currentSignature
            ) {
                return;
            }

            const nextAnalysis: DraftAnalysis = { source: "api", result };
            analysisRef.current = nextAnalysis;
            setAnalysis(nextAnalysis);
            setStatus("ready");
        } catch (caught) {
            if (requestId !== analysisRequestId.current) return;

            analyzedSignature.current = null;
            analysisRef.current = null;
            setAnalysis(null);
            setAnalysisError(errorMessage(caught, i18n.t("newReport.analyseError")));
            setStatus("error");
        }
    }, [isDemo, posts, status]);

    const publish = useCallback(async () => {
        const currentDraft = draftRef.current;
        if (!currentDraft || !user) {
            throw new Error(i18n.t("errors.noReportToPublish"));
        }

        if (publishingRef.current) {
            throw new Error(i18n.t("newReport.publishInProgress"));
        }

        publishingRef.current = true;

        try {
            if (isDemo) {
                if (!analysisRef.current || analysisRef.current.source !== "demo") {
                    throw new Error(i18n.t("errors.noReportToPublish"));
                }

                await new Promise((resolve) => setTimeout(resolve, 900));

                const now = new Date().toISOString();
                const description = orNull(currentDraft.description);

                const post: AppPostDetails = {
                    id: `p-${Date.now()}`,
                    type: currentDraft.type,
                    status: "Active",
                    animalName: orNull(currentDraft.animalName),
                    species: currentDraft.species,
                    breed: orNull(currentDraft.breed),
                    color: orNull(currentDraft.color),
                    identifyingDetails: orNull(currentDraft.identifyingDetails),
                    description,
                    shortDescription: truncate(description ?? "", 140),
                    locationDescription: orNull(currentDraft.locationDescription),
                    latitude: currentDraft.latitude,
                    longitude: currentDraft.longitude,
                    isLocationApproximate: currentDraft.isLocationApproximate,
                    incidentAt: currentDraft.incidentAt.toISOString(),
                    mainImageUrl: currentDraft.photos[0] ?? null,
                    images: currentDraft.photos.map((url, index) => ({
                        id: `img-${Date.now()}-${index}`,
                        url,
                        sortOrder: index,
                    })),
                    author: {
                        id: user.id,
                        displayName: user.displayName,
                        profileImageUrl: user.profileImageUrl,
                        isDeleted: false,
                    },
                    createdAt: now,
                    updatedAt: now,
                    resolvedAt: null,
                    isSaved: false,
                    isOwner: true,
                    commentCount: 0,
                };

                addPost(post);
                discardDraft();

                return post.id;
            }

            const publishId = publishIdRef.current ?? createPublishId();
            publishIdRef.current = publishId;

            const currentSignature = signature(currentDraft);
            const { ticket, expiresAt } = ticketFrom(analysisRef.current);
            const usableTicket = isTicketUsable(
                ticket,
                expiresAt,
                analyzedSignature.current,
                currentSignature
            )
                ? ticket
                : null;

            const form = await buildPublishFormData(
                currentDraft,
                publishId,
                usableTicket
            );
            const response = await postsService.publish(form);

            discardDraft();
            invalidateLists();
            return response.postId;
        } finally {
            publishingRef.current = false;
        }
    }, [user, isDemo, addPost, discardDraft, invalidateLists]);

    const value = useMemo(
        () => ({
            draft,
            analysis,
            status,
            analysisError,
            beginDraft,
            updateDraft,
            analyze,
            publish,
            discardDraft,
        }),
        [
            draft,
            analysis,
            status,
            analysisError,
            beginDraft,
            updateDraft,
            analyze,
            publish,
            discardDraft,
        ]
    );

    return (
        <DraftContext.Provider value={value}>{children}</DraftContext.Provider>
    );
}

export function usePublishDraft(): DraftContextValue {
    const context = useContext(DraftContext);
    if (!context) {
        throw new Error("usePublishDraft must be used inside PublishDraftProvider");
    }
    return context;
}
