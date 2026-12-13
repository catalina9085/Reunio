namespace Reunio.Api.Configuration;

/// <summary>Behaviour of the DEVELOPMENT-ONLY fake AI ("FakeAI" section).</summary>
public class FakeAIOptions
{
    public const string SectionName = "FakeAI";

    public FakeAIMode Mode { get; set; } = FakeAIMode.Deterministic;
}

public enum FakeAIMode
{
    /// <summary>Scores every candidate with a fixed, documented rule and describes found animals with a clearly fake report.</summary>
    Deterministic,

    /// <summary>A valid but empty result: no matches and no condition report.</summary>
    Empty,

    /// <summary>Throws, like an AI outage. The analysis must carry on without suggestions.</summary>
    Unavailable,

    /// <summary>
    /// Returns output the backend must NOT trust: ids that were never sent, scores outside 0..1 or not numbers,
    /// duplicate ids, oversized and blank texts, an undefined urgency. Used to exercise the sanitizing.
    /// </summary>
    Untrusted,
}
