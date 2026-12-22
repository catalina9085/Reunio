import type { TFunction } from "i18next";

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

export function matchReasonTexts(t: TFunction, match: AppPostMatch): string[] {
    return match.matchReasonMessages
        ? match.matchReasonMessages.map((message) => messageText(t, "matchReasons", message))
        : match.matchReasons;
}

export function observationTexts(t: TFunction, analysis: AppAIAnalysis): string[] {
    return analysis.observationMessages
        ? analysis.observationMessages.map((message) => messageText(t, "observations", message))
        : analysis.observations;
}

export function careRecommendationText(t: TFunction, analysis: AppAIAnalysis): string | null {
    return analysis.careRecommendationMessage
        ? messageText(t, "careRecommendations", analysis.careRecommendationMessage)
        : analysis.careRecommendation;
}

export function disclaimerText(t: TFunction, analysis: AppAIAnalysis): string {
    return analysis.disclaimerCode
        ? t(`ai.disclaimers.${analysis.disclaimerCode}`)
        : analysis.disclaimer;
}
