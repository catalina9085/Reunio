using Microsoft.Extensions.Options;
using Reunio.Api.Configuration;
using Reunio.Api.Models.Enums;

namespace Reunio.Api.Integrations.AI;

/// <summary>
/// DEVELOPMENT-ONLY stand-in for the AI provider. It works offline, is fully deterministic (no randomness, no clock,
/// no network) and NEVER looks at the photos: it only applies the simple rules below to the text fields it is given.
/// Everything it writes says so ("Fake AI"), so a screen can never mistake it for a real analysis.
///
/// Deterministic mode, per candidate:  0.50  +0.20 when both species are known and equal  +0.20 when the breeds are
/// equal (ignoring case). Found reports also get a fixed, labelled condition report.
///
/// The other modes (<see cref="FakeAIMode"/>) reproduce what the backend must survive: no result, an outage, and
/// untrusted output. Replace this registration with the Azure OpenAI client later; no service changes.
/// </summary>
public sealed class FakeAIClient : IAIClient
{
    public const string Label = "Fake AI (development only)";

    /// <summary>An id that is never part of any request, used by the Untrusted mode.</summary>
    public static readonly Guid UnknownCandidateId = new("deadbeef-0000-4000-8000-00000000fa4e");

    private readonly FakeAIMode _mode;

    public FakeAIClient(IOptions<FakeAIOptions> options, ILogger<FakeAIClient> logger)
    {
        _mode = options.Value.Mode;
        logger.LogWarning(
            "The fake AI client is active (mode {Mode}): suggestions are NOT produced by a real analysis.", _mode);
    }

    public Task<AIAnalysisResult> AnalyzeAsync(AIAnalysisRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        return _mode switch
        {
            FakeAIMode.Deterministic => Task.FromResult(Deterministic(request)),
            FakeAIMode.Empty => Task.FromResult(new AIAnalysisResult()),
            FakeAIMode.Untrusted => Task.FromResult(Untrusted(request)),
            FakeAIMode.Unavailable => throw new InvalidOperationException($"{Label}: simulated AI outage."),
            _ => throw new InvalidOperationException($"{Label}: unknown mode {_mode}."),
        };
    }

    private static AIAnalysisResult Deterministic(AIAnalysisRequest request)
    {
        var result = new AIAnalysisResult();

        // Candidates in a fixed order, so the same request always gives the same answer.
        foreach (var candidate in request.Candidates.OrderBy(candidate => candidate.PostId))
        {
            var score = 0.50;
            var reasons = new List<string>();

            if (request.Species != AnimalSpecies.Unknown
                && candidate.Species != AnimalSpecies.Unknown
                && request.Species == candidate.Species)
            {
                score += 0.20;
                reasons.Add($"{Label}: same species.");
            }

            if (!string.IsNullOrWhiteSpace(request.Breed)
                && string.Equals(request.Breed.Trim(), candidate.Breed?.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                score += 0.20;
                reasons.Add($"{Label}: same breed.");
            }

            if (reasons.Count == 0)
            {
                reasons.Add($"{Label}: chosen by location and species only; no photo was compared.");
            }

            result.Matches.Add(new AIMatchResult { PostId = candidate.PostId, Score = score, Reasons = reasons });
        }

        if (request.Type == PostType.Found)
        {
            result.Condition = new AIConditionReport
            {
                Observations = [$"{Label}: the photos were not analyzed."],
                CareRecommendation = $"{Label}: this is not a real assessment. If the animal looks hurt, contact a vet.",
                Urgency = UrgencyLevel.Low,
            };
        }

        return result;
    }

    private static AIAnalysisResult Untrusted(AIAnalysisRequest request)
    {
        var sent = request.Candidates.OrderBy(candidate => candidate.PostId).Select(candidate => candidate.PostId).ToList();
        var matches = new List<AIMatchResult>
        {
            // A post the backend never asked about.
            new() { PostId = UnknownCandidateId, Score = 0.99, Reasons = [$"{Label}: invented candidate."] },
        };

        if (sent.Count > 0)
        {
            // Out of range, and the same id twice (the better of the two must win).
            matches.Add(new() { PostId = sent[0], Score = 7.5, Reasons = [new string('x', 5000), "  ", "two", "three", "four"] });
            matches.Add(new() { PostId = sent[0], Score = 0.2, Reasons = ["duplicate"] });
        }

        if (sent.Count > 1)
        {
            matches.Add(new() { PostId = sent[1], Score = double.NaN, Reasons = ["not a number"] });
        }

        if (sent.Count > 2)
        {
            matches.Add(new() { PostId = sent[2], Score = -3, Reasons = ["negative"] });
        }

        return new AIAnalysisResult
        {
            Matches = matches,
            Condition = new AIConditionReport
            {
                Observations = Enumerable.Range(0, 20)
                    .Select(index => index % 3 == 0 ? "   " : new string('o', 1000))
                    .ToList(),
                CareRecommendation = new string('c', 5000),
                Urgency = (UrgencyLevel)99,
            },
        };
    }
}
