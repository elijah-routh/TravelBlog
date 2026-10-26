using System.Text;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using TravelBlog.Web.Models;

namespace TravelBlog.Web.Services;

public sealed record PostSectionDisplay(
    PostSection Section,
    string? AnchorId);

public static class PostSectionEditor
{
    public static string Compose(IEnumerable<string> bodies) =>
        string.Join(
            "\n\n",
            bodies.Select(body => body.Trim()));

    public static IReadOnlyList<PostSectionDisplay> Describe(
        IEnumerable<PostSection> sections)
    {
        var usedAnchors = new HashSet<string>(StringComparer.Ordinal);
        var displays = new List<PostSectionDisplay>();

        foreach (var section in sections
                     .OrderBy(section => section.SortOrder)
                     .ThenBy(section => section.Id))
        {
            var heading = string.IsNullOrWhiteSpace(section.Heading)
                ? null
                : section.Heading.Trim();
            displays.Add(new PostSectionDisplay(
                section,
                heading is null ? null : Anchor(heading, usedAnchors)));
        }

        return displays;
    }

    public static void Validate(
        IReadOnlyList<PostSectionFormModel> sections,
        ModelStateDictionary modelState,
        IReadOnlyDictionary<int, PostSection> existing)
    {
        if (sections.Count == 0)
        {
            modelState.AddModelError(
                "Sections",
                PostSectionLimits.SectionRequiredError);
            return;
        }

        if (sections.Count > PostSectionLimits.MaximumCount)
        {
            modelState.AddModelError(
                "Sections",
                PostSectionLimits.TooManySectionsError);
        }

        var seenIds = new HashSet<int>();
        var combinedLength = 0;

        for (var index = 0; index < sections.Count; index++)
        {
            var section = sections[index];
            var body = section.Body?.Trim() ?? string.Empty;
            combinedLength += body.Length;

            if (string.IsNullOrEmpty(body))
            {
                modelState.AddModelError(
                    $"Sections[{index}].Body",
                    PostSectionLimits.BodyRequiredError);
            }

            var hasNewImage = section.Image is { Length: > 0 };
            if (hasNewImage && section.RemoveImage)
            {
                modelState.AddModelError(
                    $"Sections[{index}].Image",
                    PostSectionLimits.ReplaceOrRemoveError);
            }

            var keepsExistingImage = false;
            if (section.Id is int id && id > 0)
            {
                if (!seenIds.Add(id))
                {
                    modelState.AddModelError(
                        $"Sections[{index}].Id",
                        PostSectionLimits.DuplicateSectionError);
                }
                else if (!existing.TryGetValue(id, out var stored))
                {
                    modelState.AddModelError(
                        $"Sections[{index}].Id",
                        PostSectionLimits.UnknownSectionError);
                }
                else
                {
                    keepsExistingImage =
                        !section.RemoveImage &&
                        !hasNewImage &&
                        !string.IsNullOrWhiteSpace(stored.ImagePath);
                }
            }

            var hasImage = hasNewImage || keepsExistingImage;
            var caption = section.ImageCaption?.Trim();
            var removesPhoto = section.RemoveImage && !hasNewImage;

            if (removesPhoto)
            {
                modelState.Remove($"Sections[{index}].ImageCaption");
            }
            else if (!hasImage && !string.IsNullOrEmpty(caption))
            {
                modelState.AddModelError(
                    $"Sections[{index}].ImageCaption",
                    PostSectionLimits.CaptionRequiresPhotoError);
            }
        }

        if (combinedLength > PostContentLimits.MaximumLength)
        {
            modelState.AddModelError(
                "Sections",
                PostContentLimits.MaximumLengthError);
        }
    }

    public static IReadOnlyList<string> Apply(
        Post post,
        IReadOnlyList<PostSectionFormModel> sections,
        IReadOnlyDictionary<int, StoredImage> uploadedByIndex,
        ICollection<PostSection> removed)
    {
        var existing = post.Sections.ToDictionary(section => section.Id);
        var retained = new HashSet<int>();
        var objectKeysToDelete = new List<string>();

        for (var index = 0; index < sections.Count; index++)
        {
            var input = sections[index];
            PostSection section;
            if (input.Id is int id &&
                id > 0 &&
                existing.TryGetValue(id, out var current))
            {
                section = current;
                retained.Add(id);
            }
            else
            {
                section = new PostSection();
                post.Sections.Add(section);
            }

            section.SortOrder = index;
            section.Heading = NormalizeOptional(input.Heading);
            section.Body = input.Body?.Trim() ?? string.Empty;
            ApplyImage(
                section,
                input,
                uploadedByIndex.GetValueOrDefault(index),
                objectKeysToDelete);
        }

        foreach (var orphan in post.Sections
                     .Where(section =>
                         section.Id != 0 &&
                         !retained.Contains(section.Id))
                     .ToList())
        {
            RememberImageKey(orphan, objectKeysToDelete);
            post.Sections.Remove(orphan);
            removed.Add(orphan);
        }

        post.Content = Compose(
            post.Sections
                .OrderBy(section => section.SortOrder)
                .Select(section => section.Body));

        return objectKeysToDelete;
    }

    private static void ApplyImage(
        PostSection section,
        PostSectionFormModel input,
        StoredImage? uploaded,
        ICollection<string> objectKeysToDelete)
    {
        if (uploaded is not null)
        {
            RememberImageKey(section, objectKeysToDelete);
            section.ImagePath = uploaded.PublicUrl;
            section.ImageObjectKey = uploaded.ObjectKey;
            section.ImageCaption = NormalizeOptional(input.ImageCaption);
            return;
        }

        if (input.RemoveImage ||
            string.IsNullOrWhiteSpace(section.ImagePath))
        {
            RememberImageKey(section, objectKeysToDelete);
            section.ImagePath = null;
            section.ImageObjectKey = null;
            section.ImageCaption = null;
            return;
        }

        section.ImageCaption = NormalizeOptional(input.ImageCaption);
    }

    private static void RememberImageKey(
        PostSection section,
        ICollection<string> objectKeysToDelete)
    {
        if (!string.IsNullOrWhiteSpace(section.ImageObjectKey))
        {
            objectKeysToDelete.Add(section.ImageObjectKey);
        }
    }

    private static string? NormalizeOptional(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    private static string Anchor(string heading, HashSet<string> used)
    {
        var slug = Slugify(heading);
        if (string.IsNullOrEmpty(slug))
        {
            slug = "section";
        }

        var candidate = slug;
        var suffix = 2;
        while (!used.Add(candidate))
        {
            candidate = $"{slug}-{suffix}";
            suffix++;
        }

        return candidate;
    }

    private static string Slugify(string heading)
    {
        var builder = new StringBuilder(heading.Length);
        var previousHyphen = false;

        foreach (var character in heading.Trim().ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(character))
            {
                builder.Append(character);
                previousHyphen = false;
            }
            else if (!previousHyphen && builder.Length > 0)
            {
                builder.Append('-');
                previousHyphen = true;
            }
        }

        return builder.ToString().Trim('-');
    }
}
