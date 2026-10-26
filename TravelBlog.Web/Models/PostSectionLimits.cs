namespace TravelBlog.Web.Models;

public static class PostSectionLimits
{
    public const int MaximumCount = 10;

    public const int MaximumHeadingLength = 150;

    public const int MaximumCaptionLength = 300;

    public const long MaximumRequestBodySize = 40L * 1024 * 1024;

    public const string TooManySectionsError =
        "A post cannot have more than 10 sections.";

    public const string SectionRequiredError =
        "Add at least one section.";

    public const string BodyRequiredError =
        "Section text is required.";

    public const string HeadingLengthError =
        "The heading cannot exceed 150 characters.";

    public const string CaptionLengthError =
        "The caption cannot exceed 300 characters.";

    public const string CaptionRequiresPhotoError =
        "Add a section photo to use a caption.";

    public const string ReplaceOrRemoveError =
        "Choose a replacement photo or remove the current photo, not both.";

    public const string UnknownSectionError =
        "That section does not belong to this post.";

    public const string DuplicateSectionError =
        "Each section can only be saved once.";
}
