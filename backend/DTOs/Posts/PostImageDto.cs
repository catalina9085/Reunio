namespace Reunio.Api.DTOs.Posts;

public class PostImageDto
{
    public Guid Id { get; set; }

    /// <summary>Read URL generated for this response (possibly a short-lived SAS URL). Not a permanent identifier.</summary>
    public string Url { get; set; } = string.Empty;

    public int SortOrder { get; set; }
}
