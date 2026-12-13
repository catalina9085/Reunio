import { useMemo } from "react";
import { useTranslation } from "react-i18next";

import { createFormatters, type Formatters } from "../utils/format";

/**
 * Date, time, relative-time, distance and label formatting for the selected language.
 * Returns a stable object per language, so components re-render correctly when it changes.
 */
export function useFormat(): Formatters {
    const { t, i18n } = useTranslation();
    const language = i18n.resolvedLanguage ?? i18n.language;

    // `t` changes identity whenever the language changes.
    return useMemo(() => createFormatters(language, t), [language, t]);
}
