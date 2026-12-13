import AsyncStorage from "@react-native-async-storage/async-storage";
import { getLocales } from "expo-localization";
import { createInstance } from "i18next";
import { initReactI18next } from "react-i18next";

import en from "./locales/en.json";
import ro from "./locales/ro.json";

const i18n = createInstance();

/**
 * Localization core. Everything that depends on the language lives here or in
 * the hooks next to it, so no component defines locales or detects languages on its own.
 *
 * - `en` is the fallback language.
 * - The saved preference (AsyncStorage) always wins over the device language.
 * - The device language is only used when nothing has been saved yet, and it is NOT
 *   saved automatically: only an explicit choice in Settings is persisted.
 */

export const SUPPORTED_LANGUAGES = ["en", "ro"] as const;
export type AppLanguage = (typeof SUPPORTED_LANGUAGES)[number];

export const FALLBACK_LANGUAGE: AppLanguage = "en";

export const LANGUAGE_STORAGE_KEY = "reunio.language";

/** The single place where a language is mapped to a formatting locale (dates, times, numbers). */
const LOCALES: Record<AppLanguage, string> = {
    en: "en-GB",
    ro: "ro-RO",
};

export function isSupportedLanguage(value: unknown): value is AppLanguage {
    return SUPPORTED_LANGUAGES.includes(value as AppLanguage);
}

/** Maps any language tag ("ro-RO", "en_US", "RO"...) to a supported language, or null. */
export function toSupportedLanguage(tag: string | null | undefined): AppLanguage | null {
    const primary = tag?.split(/[-_]/)[0]?.toLowerCase();
    return isSupportedLanguage(primary) ? primary : null;
}

export function localeFor(language: string | null | undefined): string {
    return LOCALES[toSupportedLanguage(language) ?? FALLBACK_LANGUAGE];
}

/** The first device language (in the user's order of preference) that the app supports, else English. */
export function detectDeviceLanguage(): AppLanguage {
    try {
        for (const locale of getLocales()) {
            const language = toSupportedLanguage(locale.languageCode ?? locale.languageTag);
            if (language) return language;
        }
    } catch {
        // Fall through to the fallback.
    }

    return FALLBACK_LANGUAGE;
}

export async function loadSavedLanguage(): Promise<AppLanguage | null> {
    try {
        const saved = await AsyncStorage.getItem(LANGUAGE_STORAGE_KEY);
        return isSupportedLanguage(saved) ? saved : null;
    } catch {
        return null;
    }
}

let initialization: Promise<AppLanguage> | null = null;

/** Initialises i18next once. Resolves with the language the app starts in. Call before rendering. */
export function initI18n(): Promise<AppLanguage> {
    initialization ??= (async () => {
        const language = (await loadSavedLanguage()) ?? detectDeviceLanguage();

        await i18n.use(initReactI18next).init({
            resources: {
                en: { translation: en },
                ro: { translation: ro },
            },
            lng: language,
            fallbackLng: FALLBACK_LANGUAGE,
            supportedLngs: [...SUPPORTED_LANGUAGES],
            interpolation: { escapeValue: false }, // React already escapes.
            returnNull: false,
        });

        return language;
    })();

    return initialization;
}

/**
 * Changes the language everywhere at once (every component using `useTranslation` re-renders)
 * and remembers the choice. Does not touch authentication or any other state.
 */
export async function setLanguage(language: AppLanguage): Promise<void> {
    await i18n.changeLanguage(language);

    try {
        await AsyncStorage.setItem(LANGUAGE_STORAGE_KEY, language);
    } catch {
        // The UI already switched; the choice just won't survive a restart.
    }
}

export function currentLanguage(): AppLanguage {
    return toSupportedLanguage(i18n.resolvedLanguage ?? i18n.language) ?? FALLBACK_LANGUAGE;
}

export default i18n;
