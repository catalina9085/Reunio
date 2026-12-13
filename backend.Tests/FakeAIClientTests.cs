using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Reunio.Api.Configuration;
using Reunio.Api.Integrations.AI;
using Reunio.Api.Models.Enums;
using DevelopmentAI = Reunio.Api.Integrations.AI.FakeAIClient; // the tests' own FakeAIClient (TestSupport) has the same name

namespace Reunio.Api.Tests;

/// <summary>The development fake AI: deterministic, offline, honest about being fake, and able to misbehave on demand.</summary>
public class FakeAIClientTests
{
    private static readonly Guid A = new("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid B = new("00000000-0000-0000-0000-00000000000b");
    private static readonly Guid C = new("00000000-0000-0000-0000-00000000000c");

    private static DevelopmentAI Client(FakeAIMode mode = FakeAIMode.Deterministic) =>
        new(Options.Create(new FakeAIOptions { Mode = mode }), NullLogger<DevelopmentAI>.Instance);

    private static AICandidatePost Candidate(Guid id, AnimalSpecies species = AnimalSpecies.Dog, string? breed = null) =>
        new() { PostId = id, Species = species, Breed = breed, ImageUrls = ["http://unreachable.invalid/a.jpg"] };

    private static AIAnalysisRequest Request(
        PostType type = PostType.Found,
        AnimalSpecies species = AnimalSpecies.Dog,
        string? breed = null,
        params AICandidatePost[] candidates) => new()
        {
            Type = type,
            Species = species,
            Breed = breed,
            ImageUrls = ["http://unreachable.invalid/new.jpg"], // never fetched: the fake doesn't touch the network
            Candidates = [.. candidates],
        };

    private static string Json(AIAnalysisResult result) => JsonSerializer.Serialize(result);

    private static double ScoreOf(AIAnalysisResult result, Guid id) => result.Matches.Single(match => match.PostId == id).Score;

    // ---------- Deterministic mode ----------

    [Fact]
    public async Task The_same_request_always_gives_the_same_answer_whatever_the_candidate_order()
    {
        var candidates = new[] { Candidate(C), Candidate(A, breed: "Beagle"), Candidate(B, AnimalSpecies.Cat) };

        var first = await Client().AnalyzeAsync(Request(breed: "beagle", candidates: candidates), default);
        var again = await Client().AnalyzeAsync(Request(breed: "beagle", candidates: candidates), default);
        var reversed = await Client().AnalyzeAsync(
            Request(breed: "beagle", candidates: candidates.Reverse().ToArray()), default);

        Assert.Equal(Json(first), Json(again));
        Assert.Equal(Json(first), Json(reversed));
        Assert.Equal([A, B, C], first.Matches.Select(match => match.PostId));
    }

    [Fact]
    public async Task Scores_follow_the_documented_species_and_breed_rule()
    {
        var result = await Client().AnalyzeAsync(
            Request(species: AnimalSpecies.Dog, breed: "Beagle", candidates:
            [
                Candidate(A, AnimalSpecies.Dog, "BEAGLE"),   // species + breed
                Candidate(B, AnimalSpecies.Dog, "Husky"),    // species only
                Candidate(C, AnimalSpecies.Cat, "Beagle"),   // breed only
            ]),
            default);

        Assert.Equal(0.90, ScoreOf(result, A), 5);
        Assert.Equal(0.70, ScoreOf(result, B), 5);
        Assert.Equal(0.70, ScoreOf(result, C), 5);
    }

    [Fact]
    public async Task An_unknown_species_is_a_wildcard_that_earns_no_species_points()
    {
        var result = await Client().AnalyzeAsync(
            Request(species: AnimalSpecies.Unknown, candidates: [Candidate(A, AnimalSpecies.Dog), Candidate(B, AnimalSpecies.Unknown)]),
            default);

        Assert.Equal(0.50, ScoreOf(result, A), 5);
        Assert.Equal(0.50, ScoreOf(result, B), 5);
    }

    [Fact]
    public async Task Every_text_it_writes_says_that_it_is_fake()
    {
        var result = await Client().AnalyzeAsync(
            Request(breed: "Beagle", candidates: [Candidate(A, breed: "Beagle"), Candidate(B, AnimalSpecies.Cat)]),
            default);

        var texts = result.Matches.SelectMany(match => match.Reasons)
            .Concat(result.Condition!.Observations)
            .Append(result.Condition.CareRecommendation!)
            .ToList();

        Assert.NotEmpty(result.Matches);
        Assert.NotEmpty(texts);
        Assert.All(texts, text => Assert.Contains("Fake AI", text));
        Assert.All(result.Matches, match => Assert.NotEmpty(match.Reasons)); // never a "match" without an explanation
    }

    [Fact]
    public async Task A_found_report_gets_a_labelled_low_urgency_condition_and_a_lost_report_none()
    {
        var found = await Client().AnalyzeAsync(Request(PostType.Found), default);
        var lost = await Client().AnalyzeAsync(Request(PostType.Lost, candidates: [Candidate(A)]), default);

        Assert.NotNull(found.Condition);
        Assert.Equal(UrgencyLevel.Low, found.Condition.Urgency);
        Assert.Contains("not analyzed", found.Condition.Observations.Single());
        Assert.Null(lost.Condition);
        Assert.Single(lost.Matches);
    }

    [Fact]
    public async Task No_candidates_means_no_matches()
    {
        var result = await Client().AnalyzeAsync(Request(PostType.Found), default);

        Assert.Empty(result.Matches);
    }

    [Fact]
    public async Task The_scores_stay_inside_what_the_backend_accepts()
    {
        var result = await Client().AnalyzeAsync(
            Request(breed: "x", candidates: [Candidate(A, breed: "x"), Candidate(B), Candidate(C, AnimalSpecies.Cat)]),
            default);

        Assert.All(result.Matches, match => Assert.InRange(match.Score, 0.0, 1.0));
        Assert.All(result.Matches, match => Assert.True(match.Reasons.Count <= 3 && match.Reasons.All(r => r.Length <= 200)));
    }

    // ---------- Other modes ----------

    [Fact]
    public async Task Empty_mode_returns_a_valid_empty_result()
    {
        var result = await Client(FakeAIMode.Empty).AnalyzeAsync(
            Request(PostType.Found, candidates: [Candidate(A), Candidate(B)]), default);

        Assert.Empty(result.Matches);
        Assert.Null(result.Condition);
    }

    [Fact]
    public async Task Unavailable_mode_fails_like_an_outage()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => Client(FakeAIMode.Unavailable).AnalyzeAsync(Request(candidates: [Candidate(A)]), default));
    }

    [Fact]
    public async Task Untrusted_mode_returns_the_kind_of_output_the_backend_must_not_believe()
    {
        var result = await Client(FakeAIMode.Untrusted).AnalyzeAsync(
            Request(candidates: [Candidate(A), Candidate(B), Candidate(C)]), default);

        var sent = new[] { A, B, C };
        Assert.Contains(result.Matches, match => !sent.Contains(match.PostId));                          // invented id
        Assert.Contains(result.Matches, match => double.IsNaN(match.Score));                              // not a number
        Assert.Contains(result.Matches, match => match.Score > 1);                                        // out of range
        Assert.Contains(result.Matches, match => match.Score < 0);                                        // negative
        Assert.Equal(2, result.Matches.Count(match => match.PostId == A));                                // duplicate id
        Assert.Contains(result.Matches, match => match.Reasons.Any(reason => reason.Length > 1000));      // oversized text
        Assert.Contains(result.Matches, match => match.Reasons.Any(string.IsNullOrWhiteSpace));           // blank text
        Assert.False(Enum.IsDefined(result.Condition!.Urgency!.Value));                                  // undefined enum
        Assert.True(result.Condition.Observations.Count > 8);
        Assert.True(result.Condition.CareRecommendation!.Length > 1000);
    }

    [Theory]
    [InlineData(FakeAIMode.Deterministic)]
    [InlineData(FakeAIMode.Empty)]
    [InlineData(FakeAIMode.Untrusted)]
    [InlineData(FakeAIMode.Unavailable)]
    public async Task A_cancelled_call_is_cancelled_in_every_mode(FakeAIMode mode)
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Client(mode).AnalyzeAsync(Request(), cancelled.Token));
    }

    [Fact]
    public async Task A_missing_request_is_rejected()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() => Client().AnalyzeAsync(null!, default));
    }

    [Fact]
    public void It_is_just_an_IAIClient_so_the_azure_client_can_replace_it_without_touching_any_service()
    {
        IAIClient client = Client();

        Assert.IsAssignableFrom<IAIClient>(client);
    }

    [Fact]
    public void The_default_mode_is_the_deterministic_one()
    {
        Assert.Equal(FakeAIMode.Deterministic, new FakeAIOptions().Mode);
    }
}
