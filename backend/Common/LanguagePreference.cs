namespace Reunio.Api.Common;

/// <summary>Chooses the language of AI-written free text from the Accept-Language header.</summary>
public static class LanguagePreference
{
    public const string Romanian = "ro";
    public const string English = "en";

    /// <summary>Returns "ro" or "en" (the default). Enum values and codes are never translated.</summary>
    public static string FromAcceptLanguage(string? headerValue)
    {
        if (string.IsNullOrWhiteSpace(headerValue))
        {
            return English;
        }

        foreach (var entry in headerValue.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var tag = entry.Split(';')[0];
            var primary = tag.Split('-')[0].ToLowerInvariant();

            if (primary is Romanian or English)
            {
                return primary;
            }
        }

        return English;
    }
}
