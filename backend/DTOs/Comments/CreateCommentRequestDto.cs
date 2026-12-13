using System.ComponentModel.DataAnnotations;
using Reunio.Api.Models;

namespace Reunio.Api.DTOs.Comments;

public class CreateCommentRequestDto
{
    [Required(AllowEmptyStrings = false)]
    [StringLength(ValidationLimits.CommentText, MinimumLength = 1)]
    public string Text { get; set; } = string.Empty;
}
