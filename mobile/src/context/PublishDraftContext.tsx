import {
    createContext,
    useCallback,
    useContext,
    useMemo,
    useRef,
    useState,
    type ReactNode,
} from "react";

import i18n from "../i18n";
import { mockAnalyze } from "../services/mockAI";
import type { AnimalSpecies, PostType } from "../types/enums";
import type { AppAnalyzePostResponse, AppPostDetails } from "../types/ui";
import { truncate } from "../utils/format";
import { useAuth } from "./AuthContext";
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
}

export type AnalysisStatus = "idle" | "analyzing" | "ready" | "error";

interface DraftContextValue {
    draft: ReportDraft | null;
    analysis: AppAnalyzePostResponse | null;
    status: AnalysisStatus;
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

export function PublishDraftProvider({ children }: { children: ReactNode }) {
    const { user } = useAuth();
    const { posts, addPost } = useReports();

    const [draft, setDraft] = useState<ReportDraft | null>(null);
    const [analysis, setAnalysis] = useState<AppAnalyzePostResponse | null>(null);
    const [status, setStatus] = useState<AnalysisStatus>("idle");
    const analyzedSignature = useRef<string | null>(null);

    const discardDraft = useCallback(() => {
        setDraft(null);
        setAnalysis(null);
        setStatus("idle");
        analyzedSignature.current = null;
    }, []);

    const beginDraft = useCallback(
        (type: PostType) => {
            // Same type: resume the unfinished draft. Otherwise start fresh.
            if (draft?.type === type) return;

            setAnalysis(null);
            setStatus("idle");
            analyzedSignature.current = null;
            setDraft(emptyDraft(type));
        },
        [draft?.type]
    );

    const updateDraft = useCallback((patch: Partial<ReportDraft>) => {
        setDraft((current) => (current ? { ...current, ...patch } : current));
    }, []);

    const analyze = useCallback(async () => {
        if (!draft) return;

        const currentSignature = signature(draft);

        // Same draft as last time (e.g. the user came back from a match
        // they opened): keep the existing results.
        if (
            analyzedSignature.current === currentSignature &&
            (status === "ready" || status === "analyzing")
        ) {
            return;
        }

        analyzedSignature.current = currentSignature;
        setStatus("analyzing");
        setAnalysis(null);

        try {
            const result = await mockAnalyze(
                {
                    type: draft.type,
                    species: draft.species,
                    breed: orNull(draft.breed),
                    color: orNull(draft.color),
                    identifyingDetails: orNull(draft.identifyingDetails),
                    description: orNull(draft.description),
                    latitude: draft.latitude,
                    longitude: draft.longitude,
                    incidentAt: draft.incidentAt.toISOString(),
                    hasPhoto: draft.photos.length > 0,
                },
                posts
            );

            // Ignore the result if the draft changed meanwhile.
            if (analyzedSignature.current === currentSignature) {
                setAnalysis(result);
                setStatus("ready");
            }
        } catch {
            analyzedSignature.current = null;
            setStatus("error");
        }
    }, [draft, posts, status]);

    const publish = useCallback(async () => {
        if (!draft || !user || !analysis) {
            throw new Error(i18n.t("errors.noReportToPublish"));
        }

        await new Promise((resolve) => setTimeout(resolve, 900));

        const now = new Date().toISOString();
        const description = orNull(draft.description);

        const post: AppPostDetails = {
            id: `p-${Date.now()}`,
            type: draft.type,
            status: "Active",
            animalName: orNull(draft.animalName),
            species: draft.species,
            breed: orNull(draft.breed),
            color: orNull(draft.color),
            identifyingDetails: orNull(draft.identifyingDetails),
            description,
            shortDescription: truncate(description ?? "", 140),
            locationDescription: orNull(draft.locationDescription),
            latitude: draft.latitude,
            longitude: draft.longitude,
            isLocationApproximate: false,
            incidentAt: draft.incidentAt.toISOString(),
            mainImageUrl: draft.photos[0] ?? null,
            images: draft.photos.map((url, index) => ({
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
    }, [draft, user, analysis, addPost, discardDraft]);

    const value = useMemo(
        () => ({
            draft,
            analysis,
            status,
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
