namespace Reunio.Api.Models.Enums;

public enum AnimalSpecies
{
    Dog,
    Cat,
    Other,

    /// <summary>
    /// The finder doesn't know the species. Valid only for Found posts (enforced by the
    /// application layer and a database CHECK constraint). Matching treats it as a wildcard.
    /// </summary>
    Unknown
}
