using System.ComponentModel.DataAnnotations;

namespace TravelBlog.Web.Models;

public class Post
{
    public int Id { get; set; }

    [Required]
    public string AuthorId { get; set; } = string.Empty;

    public ApplicationUser Author { get; set; } = null!;

    [Required(ErrorMessage = "A title is required.")]
    [StringLength(
        150,
        ErrorMessage = "The title cannot exceed 150 characters."
    )]
    public string Title { get; set; } = string.Empty;

    [Required(ErrorMessage = "A URL slug is required.")]
    [StringLength(
        160,
        ErrorMessage = "The slug cannot exceed 160 characters."
    )]
    [RegularExpression(
        @"^[a-z0-9]+(?:-[a-z0-9]+)*$",
        ErrorMessage =
            "Use lowercase letters, numbers, and hyphens only."
    )]
    public string Slug { get; set; } = string.Empty;

    [StringLength(
        350,
        ErrorMessage = "The summary cannot exceed 350 characters."
    )]
    public string? Summary { get; set; }

    [Required(ErrorMessage = "Post content is required.")]
    [StringLength(
        PostContentLimits.MaximumLength,
        ErrorMessage = PostContentLimits.MaximumLengthError)]
    public string Content { get; set; } = string.Empty;

    [Display(Name = "Image path")]
    public string? ImagePath { get; set; }

    public string? ImageObjectKey { get; set; }

    [Required(ErrorMessage = "A category is required.")]
    [EnumDataType(typeof(PostCategory), ErrorMessage = "Select a valid category.")]
    [Display(Name = "Category")]
    public PostCategory Category { get; set; } = PostCategory.LiteratureAndStuff;

    [Display(Name = "Published")]
    public bool IsPublished { get; set; }

    [Display(Name = "Table of contents")]
    public bool ShowTableOfContents { get; set; }

    [Display(Name = "Hidden")]
    public bool IsHidden { get; set; }

    [Display(Name = "Created")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [Display(Name = "Last updated")]
    public DateTime? UpdatedAt { get; set; }

    public ICollection<PostSection> Sections { get; set; } = [];

    public ICollection<PostComment> Comments { get; set; } = [];

    public ICollection<PostLike> Likes { get; set; } = [];

    public ICollection<PostView> Views { get; set; } = [];
}