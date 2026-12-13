using Reunio.Api.DTOs.Posts;
using Reunio.Api.Models.Enums;
using Reunio.Api.Services.Analysis;

namespace Reunio.Api.Tests;

/// <summary>The "does this ticket describe exactly this report?" rule, tested on its own.</summary>
public class AnalysisSessionTests
{
    private static readonly DateTimeOffset Incident = new(2026, 12, 1, 10, 30, 0, TimeSpan.Zero);

    private static PostFormData Form(Func<PostFormData, PostFormData>? change = null)
    {
        var form = PostFormData.From(new AnalyzePostRequestDto
        {
            Type = PostType.Lost,
            Species = AnimalSpecies.Dog,
            AnimalName = "Rex",
            Breed = "Labrador",
            IdentifyingDetails = "Red collar",
            Description = "Friendly",
            Latitude = 44.4268,
            Longitude = 26.1025,
            LocationDescription = "Park",
            IncidentAt = Incident,
            IsLocationApproximate = false,
        });

        return change is null ? form : change(form);
    }

    private static PhotoFingerprint Fingerprint(string hash, string type = "image/jpeg", long length = 100) =>
        new(type, length, hash);

    private static AnalysisSession Session(params PhotoFingerprint[] photos) => new()
    {
        Form = Form(),
        Photos = photos
            .Select((p, i) => new StagedPhoto($"drafts/u/a/{i}.jpg", p.ContentType, i, p.Length, p.Sha256))
            .ToList(),
    };

    [Fact]
    public void Identical_form_and_photos_match()
    {
        var session = Session(Fingerprint("aa"), Fingerprint("bb"));

        Assert.True(session.DescribesExactly(Form(), [Fingerprint("aa"), Fingerprint("bb")]));
    }

    [Fact]
    public void Surrounding_whitespace_is_normalized_away_but_real_text_changes_are_not()
    {
        var session = Session(Fingerprint("aa"));

        var sameAfterNormalizing = PostFormData.From(new AnalyzePostRequestDto
        {
            Type = PostType.Lost,
            Species = AnimalSpecies.Dog,
            AnimalName = "  Rex ",
            Breed = "Labrador",
            IdentifyingDetails = "Red collar",
            Description = "Friendly\n",
            Latitude = 44.4268,
            Longitude = 26.1025,
            LocationDescription = "Park",
            IncidentAt = Incident.ToOffset(TimeSpan.FromHours(2)),
            IsLocationApproximate = false,
        });

        Assert.True(session.DescribesExactly(sameAfterNormalizing, [Fingerprint("aa")]));
        Assert.False(session.DescribesExactly(Form(f => f with { Description = "Friendly!" }), [Fingerprint("aa")]));
    }

    [Theory]
    [InlineData("Type")]
    [InlineData("Species")]
    [InlineData("AnimalName")]
    [InlineData("Breed")]
    [InlineData("IdentifyingDetails")]
    [InlineData("Description")]
    [InlineData("Latitude")]
    [InlineData("Longitude")]
    [InlineData("LocationDescription")]
    [InlineData("IncidentAt")]
    [InlineData("IsLocationApproximate")]
    public void Every_analyzed_field_invalidates_the_session_when_it_changes(string field)
    {
        var session = Session(Fingerprint("aa"));

        var changed = Form(f => field switch
        {
            "Type" => f with { Type = PostType.Found },
            "Species" => f with { Species = AnimalSpecies.Cat },
            "AnimalName" => f with { AnimalName = "Max" },
            "Breed" => f with { Breed = null },
            "IdentifyingDetails" => f with { IdentifyingDetails = "Blue collar" },
            "Description" => f with { Description = "Shy" },
            "Latitude" => f with { Latitude = f.Latitude + 0.0001 },
            "Longitude" => f with { Longitude = f.Longitude + 0.0001 },
            "LocationDescription" => f with { LocationDescription = "Elsewhere" },
            "IncidentAt" => f with { IncidentAt = f.IncidentAt.AddSeconds(1) },
            "IsLocationApproximate" => f with { IsLocationApproximate = true },
            _ => throw new ArgumentOutOfRangeException(nameof(field)),
        });

        Assert.False(session.DescribesExactly(changed, [Fingerprint("aa")]));
    }

    [Fact]
    public void Photo_identity_order_count_type_and_size_all_matter()
    {
        var session = Session(Fingerprint("aa"), Fingerprint("bb"));

        Assert.False(session.DescribesExactly(Form(), [Fingerprint("bb"), Fingerprint("aa")]));            // order
        Assert.False(session.DescribesExactly(Form(), [Fingerprint("aa")]));                               // fewer
        Assert.False(session.DescribesExactly(Form(), [Fingerprint("aa"), Fingerprint("bb"), Fingerprint("cc")])); // more
        Assert.False(session.DescribesExactly(Form(), [Fingerprint("aa"), Fingerprint("cc")]));            // different bytes
        Assert.False(session.DescribesExactly(Form(), [Fingerprint("aa"), Fingerprint("bb", type: "image/png")])); // type
        Assert.False(session.DescribesExactly(Form(), [Fingerprint("aa"), Fingerprint("bb", length: 101)]));  // size
    }

    [Fact]
    public void A_session_without_fingerprints_never_matches()
    {
        // e.g. a ticket produced before fingerprints existed: the hash is missing, so it can't prove anything.
        var legacy = new AnalysisSession
        {
            Form = Form(),
            Photos = [new StagedPhoto("drafts/u/a/0.jpg", "image/jpeg", 0, 0, null!)],
        };

        Assert.False(legacy.DescribesExactly(Form(), [Fingerprint("aa", length: 0)]));
    }

    [Fact]
    public void A_session_with_no_photos_does_not_match_a_publish_with_photos()
    {
        Assert.False(Session().DescribesExactly(Form(), [Fingerprint("aa")]));
    }
}
