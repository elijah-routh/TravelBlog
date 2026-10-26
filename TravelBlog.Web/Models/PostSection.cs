using System.ComponentModel.DataAnnotations;

namespace TravelBlog.Web.Models;

public class PostSection
{
    public int Id { get; set; }

    public int PostId { get; set; }

    public Post Post { get; set; } = null!;

    public int SortOrder { get; set; }

    [StringLength(PostSectionLimits.MaximumHeadingLength)]
    public string? Heading { get; set; }

    [Required]
    [StringLength(PostContentLimits.MaximumLength)]
    public string Body { get; set; } = string.Empty;

    public string? ImagePath { get; set; }

    public string? ImageObjectKey { get; set; }

    [StringLength(PostSectionLimits.MaximumCaptionLength)]
    public string? ImageCaption { get; set; }
}
