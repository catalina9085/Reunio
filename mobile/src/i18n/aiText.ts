import type { TFunction } from "i18next";

import type { AIAnalysis, PostMatch } from "../types/ai";
import type { AIMessage, AppAIAnalysis, AppPostMatch } from "../types/ui";

/**
 * Resolves AI results into text in the selected language.
 * Messages carrying a code are translated here (so they follow the language live);
 * plain text returned by a real backend is shown unchanged.
 */

function messageText(t: TFunction, group: string, message: AIMessage): string {
    return t(`ai.${group}.${message.code}`, {
        species: message.species ? t(`enums.speciesLower.${message.species}`) : "",
    });
}

export function matchReasonTexts(
    t: TFunction,
    match: AppPostMatch | PostMatch
): string[] {
    if ("matchReasonMessages" in match && match.matchReasonMessages) {
        return match.matchReasonMessages.map((message) =>
            messageText(t, "matchReasons", message)
        );
    }

    if ("matchReasons" in match) return match.matchReasons;
    return match.reasons ?? [];
}

export function observationTexts(
    t: TFunction,
    analysis: AppAIAnalysis | AIAnalysis
): string[] {
    if ("observationMessages" in analysis && analysis.observationMessages) {
        return analysis.observationMessages.map((message) =>
            messageText(t, "observations", message)
        );
    }

    return analysis.observations ?? [];
}

export function careRecommendationText(
    t: TFunction,
    analysis: AppAIAnalysis | AIAnalysis
): string | null {
    if ("careRecommendationMessage" in analysis && analysis.careRecommendationMessage) {
        return messageText(t, "careRecommendations", analysis.careRecommendationMessage);
    }

    return analysis.careRecommendation;
}

export function disclaimerText(
    t: TFunction,
    analysis: AppAIAnalysis | AIAnalysis
): string {
    if (analysis.disclaimerCode) {
        return t(`ai.disclaimers.${analysis.disclaimerCode}`);
    }

    return "disclaimer" in analysis ? analysis.disclaimer : "";
}
