using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using System.ComponentModel.DataAnnotations;

namespace TravelBlog.Web.Models;

public sealed class PostSectionFormModel
{
    public int? Id { get; set; }

    [StringLength(
        PostSectionLimits.MaximumHeadingLength,
        ErrorMessage = PostSectionLimits.HeadingLengthError)]
    [Display(Name = "Heading")]
    public string? Heading { get; set; }

    [StringLength(
        PostContentLimits.MaximumLength,
        ErrorMessage = PostContentLimits.MaximumLengthError)]
    [Display(Name = "Section text")]
    public string? Body { get; set; }

    [Display(Name = "Section photo")]
    public IFormFile? Image { get; set; }

    [StringLength(
        PostSectionLimits.MaximumCaptionLength,
        ErrorMessage = PostSectionLimits.CaptionLengthError)]
    [Display(Name = "Caption")]
    public string? ImageCaption { get; set; }

    [Display(Name = "Remove section photo")]
    public bool RemoveImage { get; set; }

    [BindNever]
    public string? CurrentImagePath { get; set; }
}
