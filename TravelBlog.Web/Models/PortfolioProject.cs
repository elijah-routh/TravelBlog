namespace TravelBlog.Web.Models;

public sealed class PortfolioProject
{
    public required string Title { get; init; }

    public required string PicturePath { get; init; }

    public required string Description { get; init; }

    public string? SeeMoreUrl { get; init; }
}

public sealed class PortfolioViewModel
{
    public required IReadOnlyList<PortfolioProject> Projects { get; init; }
}
