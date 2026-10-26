using System.Net;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TravelBlog.Web.Authorization;
using TravelBlog.Web.Data;
using TravelBlog.Web.Models;
using TravelBlog.Web.Services;

namespace TravelBlog.Web.Tests;

[Collection(IntegrationTestCollection.Name)]
public sealed class PostSectionTests
{
    private const string Password = "Test-pass1!";
    private static readonly byte[] PngBytes =
        [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x01];

    private readonly TravelBlogWebApplicationFactory _factory;

    public PostSectionTests(TravelBlogWebApplicationFactory factory)
    {
        _factory = factory;
        _factory.ImageStorage.Reset();
    }

    [Fact]
    public async Task CreateStoresSectionsPhotoAndFeaturedImage()
    {
        var author = await CreateUserAsync("Section Author");
        using var client = await LoginAsync(author.Email!);
        var token = await GetAntiforgeryTokenAsync(client, "/Posts/Create");
        var slug = UniqueSlug("section-create");
        using var form = MultipartForm(
            token,
            [
                ("Title", "Headed journey"),
                ("Slug", slug),
                ("Summary", "A short card introduction."),
                ("Category", "1"),
                ("IsPublished", "true"),
                ("ShowTableOfContents", "true"),
                ("Sections[0].Heading", "Arrival"),
                ("Sections[0].Body", "We reached the ridge."),
                ("Sections[0].ImageCaption", "The last light"),
                ("Sections[1].Heading", "Departure"),
                ("Sections[1].Body", "We left at dawn.")
            ],
            ("FeaturedImage", PngBytes, "image/png", "featured.png"),
            ("Sections[0].Image", PngBytes, "image/png", "ridge.png"));

        var response = await client.PostAsync("/Posts/Create", form);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(2, _factory.ImageStorage.Uploads.Count);
        Post stored = null!;
        await WithServicesAsync(async services =>
        {
            stored = await services.GetRequiredService<BlogDbContext>()
                .Posts
                .Include(post => post.Sections)
                .SingleAsync(post => post.Slug == slug);
        });

        Assert.Equal(
            "We reached the ridge.\n\nWe left at dawn.",
            stored.Content);
        Assert.True(stored.ShowTableOfContents);
        Assert.Equal(_factory.ImageStorage.Uploads[0].PublicUrl, stored.ImagePath);
        var sections = stored.Sections.OrderBy(section => section.SortOrder).ToList();
        Assert.Equal(["Arrival", "Departure"], sections.Select(section => section.Heading));
        Assert.Equal("The last light", sections[0].ImageCaption);
        Assert.Equal(_factory.ImageStorage.Uploads[1].ObjectKey, sections[0].ImageObjectKey);
        Assert.Null(sections[1].ImagePath);

        var html = await client.GetStringAsync($"/Posts/Details?slug={slug}");
        Assert.Contains("A short card introduction.", html);
        Assert.Contains("post-detail-image", html);
        Assert.Contains("post-toc", html);
        Assert.Contains("href=\"#arrival\"", html);
        Assert.Contains("href=\"#departure\"", html);
        Assert.Contains("We reached the ridge.", html);
        Assert.Contains("We left at dawn.", html);
        Assert.Contains("alt=\"The last light\"", html);
        Assert.Contains("The last light", html);
        Assert.Contains(sections[0].ImagePath!, html);
    }

    [Fact]
    public async Task EditReordersSectionsAndCanRemoveAPhoto()
    {
        var author = await CreateUserAsync("Section Editor");
        var created = await CreateSectionPostAsync(author);
        using var client = await LoginAsync(author.Email!);
        var token = await GetAntiforgeryTokenAsync(
            client,
            $"/Posts/Edit/{created.Post.Id}");
        using var reorder = MultipartForm(
            token,
            [
                ("Id", created.Post.Id.ToString()),
                ("Title", created.Post.Title),
                ("Slug", created.Post.Slug),
                ("Summary", "Still the introduction."),
                ("Category", "1"),
                ("IsPublished", "true"),
                ("Sections[0].Id", created.Second.Id.ToString()),
                ("Sections[0].Heading", "Departure"),
                ("Sections[0].Body", "We left at dawn."),
                ("Sections[1].Id", created.First.Id.ToString()),
                ("Sections[1].Heading", "Arrival"),
                ("Sections[1].Body", "We reached the ridge."),
                ("Sections[1].ImageCaption", "The last light")
            ]);

        var reorderResponse = await client.PostAsync(
            $"/Posts/Edit/{created.Post.Id}",
            reorder);

        Assert.Equal(HttpStatusCode.Redirect, reorderResponse.StatusCode);
        await WithServicesAsync(async services =>
        {
            var stored = await services.GetRequiredService<BlogDbContext>()
                .Posts
                .Include(post => post.Sections)
                .SingleAsync(post => post.Id == created.Post.Id);
            var ordered = stored.Sections
                .OrderBy(section => section.SortOrder)
                .ToList();
            Assert.Equal(
                ["Departure", "Arrival"],
                ordered.Select(section => section.Heading));
            Assert.Equal(
                "We left at dawn.\n\nWe reached the ridge.",
                stored.Content);
            Assert.Equal(created.SectionObjectKey, ordered[1].ImageObjectKey);
        });
        Assert.Empty(_factory.ImageStorage.DeletedObjectKeys);

        var removeToken = await GetAntiforgeryTokenAsync(
            client,
            $"/Posts/Edit/{created.Post.Id}");
        using var remove = MultipartForm(
            removeToken,
            [
                ("Id", created.Post.Id.ToString()),
                ("Title", created.Post.Title),
                ("Slug", created.Post.Slug),
                ("Category", "1"),
                ("IsPublished", "true"),
                ("Sections[0].Id", created.Second.Id.ToString()),
                ("Sections[0].Heading", "Departure"),
                ("Sections[0].Body", "We left at dawn."),
                ("Sections[1].Id", created.First.Id.ToString()),
                ("Sections[1].Heading", "Arrival"),
                ("Sections[1].Body", "We reached the ridge."),
                ("Sections[1].RemoveImage", "true")
            ]);

        var removeResponse = await client.PostAsync(
            $"/Posts/Edit/{created.Post.Id}",
            remove);

        Assert.Equal(HttpStatusCode.Redirect, removeResponse.StatusCode);
        Assert.Equal(
            [created.SectionObjectKey],
            _factory.ImageStorage.DeletedObjectKeys);
        await WithServicesAsync(async services =>
        {
            var stored = await services.GetRequiredService<BlogDbContext>()
                .PostSections
                .SingleAsync(section => section.Id == created.First.Id);
            Assert.Null(stored.ImagePath);
            Assert.Null(stored.ImageObjectKey);
            Assert.Null(stored.ImageCaption);
        });
    }

    [Fact]
    public async Task TooManySectionsAndCombinedLengthAreRejected()
    {
        var author = await CreateUserAsync("Section Limits");
        using var client = await LoginAsync(author.Email!);
        var tooManySlug = UniqueSlug("too-many-sections");
        var tooManyToken = await GetAntiforgeryTokenAsync(client, "/Posts/Create");
        var tooManyFields = new List<(string Key, string Value)>
        {
            ("Title", "Too many sections"),
            ("Slug", tooManySlug),
            ("Category", "1"),
            ("IsPublished", "true")
        };
        for (var index = 0; index < PostSectionLimits.MaximumCount + 1; index++)
        {
            tooManyFields.Add(($"Sections[{index}].Body", $"Section {index}"));
        }

        using var tooMany = MultipartForm(tooManyToken, tooManyFields);
        var tooManyResponse = await client.PostAsync("/Posts/Create", tooMany);
        var tooManyHtml = await tooManyResponse.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, tooManyResponse.StatusCode);
        Assert.Contains(PostSectionLimits.TooManySectionsError, tooManyHtml);

        var longSlug = UniqueSlug("long-sections");
        var longToken = await GetAntiforgeryTokenAsync(client, "/Posts/Create");
        using var tooLong = MultipartForm(
            longToken,
            [
                ("Title", "Combined length"),
                ("Slug", longSlug),
                ("Category", "1"),
                ("IsPublished", "true"),
                ("Sections[0].Body", new string('a', 30_000)),
                ("Sections[1].Body", new string('b', 20_001))
            ]);
        var tooLongResponse = await client.PostAsync("/Posts/Create", tooLong);
        var tooLongHtml = await tooLongResponse.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, tooLongResponse.StatusCode);
        Assert.Contains(PostContentLimits.MaximumLengthError, tooLongHtml);
        await WithServicesAsync(async services =>
        {
            var context = services.GetRequiredService<BlogDbContext>();
            Assert.False(await context.Posts.AnyAsync(post =>
                post.Slug == tooManySlug || post.Slug == longSlug));
        });
    }

    [Fact]
    public async Task DeletingPostDeletesSectionPhoto()
    {
        var author = await CreateUserAsync("Section Delete");
        var post = await CreateStoredPostAsync(
            author,
            "section-delete",
            featuredKey: "managed/featured.png",
            sectionKey: "managed/section.png");
        using var client = await LoginAsync(author.Email!);
        var token = await GetAntiforgeryTokenAsync(
            client,
            $"/Posts/Delete/{post.Id}");
        using var form = MultipartForm(token, [("id", post.Id.ToString())]);

        var response = await client.PostAsync($"/Posts/Delete/{post.Id}", form);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(
            ["managed/featured.png", "managed/section.png"],
            _factory.ImageStorage.DeletedObjectKeys.OrderBy(key => key));
    }

    [Fact]
    public async Task LegacyPostAndContactMessageRenderPlainContent()
    {
        var author = await CreateUserAsync("Plain Content Author");
        var legacy = await CreateStoredPostAsync(author, "legacy-body");
        using var client = await LoginAsync(author.Email!);
        var legacyHtml = await client.GetStringAsync(
            $"/Posts/Details?slug={legacy.Slug}");

        Assert.Contains("Plain post body.", legacyHtml);
        Assert.DoesNotContain("post-toc", legacyHtml);

        var contactToken = await GetAntiforgeryTokenAsync(client, "/Home/Contact");
        var contactTitle = $"Question {Guid.NewGuid():N}";
        using var contactResponse = await client.PostAsync(
            "/Home/Contact",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["Title"] = contactTitle,
                ["Content"] = "Please look at this message.",
                ["__RequestVerificationToken"] = contactToken
            }));
        Assert.Equal(HttpStatusCode.OK, contactResponse.StatusCode);

        Post message = null!;
        await WithServicesAsync(async services =>
        {
            var context = services.GetRequiredService<BlogDbContext>();
            message = await context.Posts
                .Include(post => post.Sections)
                .SingleAsync(post => post.Title == contactTitle);
            Assert.Empty(message.Sections);
        });

        var admin = await CreateUserAsync("Section Contact Admin", isAdmin: true);
        using var adminClient = await LoginAsync(admin.Email!);
        var contactHtml = await adminClient.GetStringAsync(
            $"/Posts/Details?slug={message.Slug}");

        Assert.Contains("Please look at this message.", contactHtml);
        Assert.DoesNotContain("post-toc", contactHtml);
    }

    private async Task<(Post Post, PostSection First, PostSection Second, string SectionObjectKey)>
        CreateSectionPostAsync(ApplicationUser author)
    {
        using var client = await LoginAsync(author.Email!);
        var token = await GetAntiforgeryTokenAsync(client, "/Posts/Create");
        var slug = UniqueSlug("section-edit");
        using var form = MultipartForm(
            token,
            [
                ("Title", "Editable sections"),
                ("Slug", slug),
                ("Summary", "Still the introduction."),
                ("Category", "1"),
                ("IsPublished", "true"),
                ("Sections[0].Heading", "Arrival"),
                ("Sections[0].Body", "We reached the ridge."),
                ("Sections[0].ImageCaption", "The last light"),
                ("Sections[1].Heading", "Departure"),
                ("Sections[1].Body", "We left at dawn.")
            ],
            ("Sections[0].Image", PngBytes, "image/png", "ridge.png"));
        var response = await client.PostAsync("/Posts/Create", form);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

        Post? post = null;
        await WithServicesAsync(async services =>
        {
            post = await services.GetRequiredService<BlogDbContext>()
                .Posts
                .Include(candidate => candidate.Sections)
                .SingleAsync(candidate => candidate.Slug == slug);
        });
        var ordered = post!.Sections.OrderBy(section => section.SortOrder).ToList();
        return (post, ordered[0], ordered[1], ordered[0].ImageObjectKey!);
    }

    private async Task<Post> CreateStoredPostAsync(
        ApplicationUser author,
        string label,
        string? featuredKey = null,
        string? sectionKey = null)
    {
        Post? created = null;
        await WithServicesAsync(async services =>
        {
            created = new Post
            {
                AuthorId = author.Id,
                Title = $"{label}-{Guid.NewGuid():N}",
                Slug = UniqueSlug(label),
                Content = "Plain post body.",
                ImagePath = featuredKey is null
                    ? null
                    : $"https://images.example.test/{featuredKey}",
                ImageObjectKey = featuredKey,
                Category = PostCategory.LiteratureAndStuff,
                IsPublished = true,
                CreatedAt = DateTime.UtcNow
            };
            if (sectionKey is not null)
            {
                created.Sections.Add(new PostSection
                {
                    SortOrder = 0,
                    Body = "Plain post body.",
                    ImagePath = $"https://images.example.test/{sectionKey}",
                    ImageObjectKey = sectionKey
                });
            }

            var context = services.GetRequiredService<BlogDbContext>();
            context.Posts.Add(created);
            await context.SaveChangesAsync();
        });
        return created!;
    }

    private HttpClient CreateClient() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = true
        });

    private async Task<HttpClient> LoginAsync(string email)
    {
        var client = CreateClient();
        var token = await GetAntiforgeryTokenAsync(
            client,
            "/Identity/Account/Login");
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Input.Email"] = email,
            ["Input.Password"] = Password,
            ["Input.RememberMe"] = "false",
            ["__RequestVerificationToken"] = token
        });
        var response = await client.PostAsync("/Identity/Account/Login", form);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return client;
    }

    private async Task<ApplicationUser> CreateUserAsync(
        string displayName,
        bool isAdmin = false)
    {
        ApplicationUser? created = null;
        await WithServicesAsync(async services =>
        {
            var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
            created = new ApplicationUser
            {
                DisplayName = displayName,
                UserName = $"{Guid.NewGuid():N}@example.test",
                EmailConfirmed = true
            };
            created.Email = created.UserName;
            Assert.True((await userManager.CreateAsync(created, Password)).Succeeded);

            if (isAdmin)
            {
                var roleManager = services.GetRequiredService<RoleManager<IdentityRole>>();
                if (!await roleManager.RoleExistsAsync(RoleNames.Admin))
                {
                    Assert.True((await roleManager.CreateAsync(
                        new IdentityRole(RoleNames.Admin))).Succeeded);
                }

                Assert.True((await userManager.AddToRoleAsync(
                    created,
                    RoleNames.Admin)).Succeeded);
            }
        });
        return created!;
    }

    private async Task WithServicesAsync(Func<IServiceProvider, Task> action)
    {
        using var scope = _factory.Services.CreateScope();
        await action(scope.ServiceProvider);
    }

    private static async Task<string> GetAntiforgeryTokenAsync(
        HttpClient client,
        string path)
    {
        var response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        var match = Regex.Match(
            html,
            "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"");
        Assert.True(match.Success, $"No antiforgery token found at {path}.");
        return WebUtility.HtmlDecode(match.Groups[1].Value);
    }

    private static MultipartFormDataContent MultipartForm(
        string token,
        IEnumerable<(string Key, string Value)> fields,
        params (string Name, byte[] Content, string ContentType, string FileName)[] files)
    {
        var form = new MultipartFormDataContent();
        foreach (var (key, value) in fields.Append(
                     ("__RequestVerificationToken", token)))
        {
            form.Add(new StringContent(value), key);
        }

        foreach (var (name, content, contentType, fileName) in files)
        {
            var file = new ByteArrayContent(content);
            file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
            form.Add(file, name, fileName);
        }

        return form;
    }

    private static string UniqueSlug(string prefix) =>
        $"{prefix}-{Guid.NewGuid():N}";
}
