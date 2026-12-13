namespace Reunio.Api.Models;

/// <summary>
/// Single source of truth for text lengths. Used by both the DbContext column sizes and the
/// DTO validation attributes so the two can't drift apart.
/// </summary>
public static class ValidationLimits
{
    public const int AnimalName = 60;
    public const int Breed = 60;
    public const int IdentifyingDetails = 1500;
    public const int Description = 1500;
    public const int LocationDescription = 200;

    public const int CommentText = 500;
    public const int ReportDetails = 500;

    public const int DisplayNameMin = 2;
    public const int DisplayName = 100;
    public const int Email = 256;
    public const int ExternalUserId = 128;

    public const int BlobName = 256;
    public const int ContentType = 100;
}
