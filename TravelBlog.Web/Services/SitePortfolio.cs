using TravelBlog.Web.Models;

namespace TravelBlog.Web.Services;

public static class SitePortfolio
{
    public static IReadOnlyList<PortfolioProject> Projects { get; } =
    [
        new PortfolioProject
        {
            Title = "Giant Lampoon",
            PicturePath = "~/images/portfolio/NutLogoSmall.png",
            Description =
                "This site. A place for writing, book clubs, and discussion",
            SeeMoreUrl = "https://giantlampoon.com/"
        },
        new PortfolioProject
        {
            Title = "DinoToss",
            PicturePath = "~/images/portfolio/DinoToss.png",
            Description =
                "A super cool game where you throw dinosaurs into outer space.",
            SeeMoreUrl = "https://eliscookie.itch.io/dinotoss"
        },
        new PortfolioProject
        {
            Title = "Terratrot",
            PicturePath = "~/images/portfolio/placeholder.svg",
            Description =
                "An interactive map for saving places you have been and " +
                "finding new ones to see.",
            SeeMoreUrl = null
        }
    ];
}
