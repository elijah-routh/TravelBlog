using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using TravelBlog.Web.Authorization;
using TravelBlog.Web.Data;
using TravelBlog.Web.Models;
using TravelBlog.Web.Services;

namespace TravelBlog.Web.Controllers;

[Authorize]
public class PostsController : Controller
{
    private readonly BlogDbContext _context;
    private readonly IAuthorizationService _authorizationService;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IImageStorage _imageStorage;
    private readonly IImageUploadRateLimiter _imageUploadRateLimiter;
    private readonly INutPlaceholderImages _nutPlaceholders;
    private readonly ILogger<PostsController> _logger;

    public PostsController(
        BlogDbContext context,
        IAuthorizationService authorizationService,
        UserManager<ApplicationUser> userManager,
        IImageStorage imageStorage,
        IImageUploadRateLimiter imageUploadRateLimiter,
        INutPlaceholderImages nutPlaceholders,
        ILogger<PostsController> logger)
    {
        _context = context;
        _authorizationService = authorizationService;
        _userManager = userManager;
        _imageStorage = imageStorage;
        _imageUploadRateLimiter = imageUploadRateLimiter;
        _nutPlaceholders = nutPlaceholders;
        _logger = logger;
    }

    // GET: /Posts
    [AllowAnonymous]
    public async Task<IActionResult> Index(
        string? scope,
        string? sort,
        string? status,
        string? gallery,
        bool showHidden = false)
    {
        var normalizedScope = PostListScope.Normalize(scope);
        if (normalizedScope == PostListScope.Mine &&
            User.Identity?.IsAuthenticated != true)
        {
            return Challenge();
        }

        var normalizedSort = PostSortOrder.Normalize(sort);
        var normalizedStatus = PostPublishFilter.Normalize(status);
        var isCompactGallery = PostGallerySize.IsCompact(gallery);
        var userId = _userManager.GetUserId(User);
        var isAdmin = User.IsInRole(RoleNames.Admin);
        var includeHidden = isAdmin && showHidden;

        var query = _context.Posts
            .AsNoTracking()
            .Include(post => post.Author)
            .ExcludeContact()
            .AsQueryable();

        if (normalizedScope == PostListScope.Mine)
        {
            query = query.Where(post => post.AuthorId == userId);
            query = normalizedStatus switch
            {
                PostPublishFilter.Unpublished =>
                    query.Where(post => !post.IsPublished),
                PostPublishFilter.Both => query,
                _ => query.Where(post => post.IsPublished)
            };
        }
        else
        {
            query = query.Where(post => post.IsPublished);
            if (!includeHidden)
            {
                query = query.Where(post => !post.IsHidden);
            }
        }

        query = normalizedSort switch
        {
            PostSortOrder.Oldest => query.OrderBy(post => post.CreatedAt),
            PostSortOrder.MostLiked => query
                .OrderByDescending(post => post.Likes.Count)
                .ThenByDescending(post => post.CreatedAt),
            _ => query.OrderByDescending(post => post.CreatedAt)
        };

        var posts = await query.ToListAsync();
        var currentUser = await _userManager.GetUserAsync(User);
        var postIds = posts.Select(post => post.Id).ToList();
        var (likeCounts, viewCounts) =
            await EngagementQueries.CountPostsAsync(_context, postIds);
        var likedPostIds = string.IsNullOrWhiteSpace(userId) || postIds.Count == 0
            ? new HashSet<int>()
            : (await _context.PostLikes
                .AsNoTracking()
                .Where(like =>
                    like.UserId == userId &&
                    postIds.Contains(like.PostId))
                .Select(like => like.PostId)
                .ToListAsync())
                .ToHashSet();

        return View(new PostsIndexViewModel
        {
            Posts = posts,
            Scope = normalizedScope,
            Sort = normalizedSort,
            Status = normalizedScope == PostListScope.Mine
                ? normalizedStatus
                : PostPublishFilter.Published,
            ShowUnpublished = normalizedScope == PostListScope.Mine &&
                normalizedStatus != PostPublishFilter.Published,
            ShowHidden = includeHidden,
            IsAdmin = isAdmin,
            IsCompactGallery = isCompactGallery,
            IsAuthenticated = User.Identity?.IsAuthenticated == true,
            CanWrite = UserWriteAccess.CanWriteContent(currentUser),
            CanLike = UserWriteAccess.CanWriteContent(currentUser),
            LikeCounts = likeCounts,
            ViewCounts = viewCounts,
            LikedPostIds = likedPostIds
        });
    }

    // GET: /Posts/Details/colca-canyon
    [AllowAnonymous]
    public async Task<IActionResult> Details(string? slug)
    {
        if (string.IsNullOrWhiteSpace(slug))
        {
            return NotFound();
        }

        var post = await _context.Posts
            .AsNoTracking()
            .Include(post => post.Author)
            .Include(post => post.Sections)
            .FirstOrDefaultAsync(post => post.Slug == slug);

        if (post is null)
        {
            return NotFound();
        }

        if (PostCategories.IsContact(post.Category) &&
            !User.IsInRole(RoleNames.Admin))
        {
            return NotFound();
        }

        if (!await CanViewPostAsync(post))
        {
            if (User.Identity?.IsAuthenticated != true)
            {
                return !post.IsPublished
                    ? Challenge()
                    : NotFound();
            }

            if (post.IsPublished && post.IsHidden)
            {
                return NotFound();
            }

            return Forbid();
        }

        if (PostVisibility.IsPubliclyListed(post))
        {
            await RecordPostViewAsync(post.Id);
        }

        var viewModel = await BuildPostDetailsViewModelAsync(post);
        SiteBranding.SetPostShareMetadata(ViewData, post, Url, _nutPlaceholders);
        return View(viewModel);
    }

    [HttpPost]
    [Authorize(Roles = RoleNames.Admin)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Hide(int id)
    {
        var post = await _context.Posts
            .FirstOrDefaultAsync(existing => existing.Id == id);
        if (post is null || PostCategories.IsContact(post.Category))
        {
            return NotFound();
        }

        post.IsHidden = true;
        post.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        TempData["StatusMessage"] = "Post hidden.";
        return RedirectToAction(nameof(Details), new { slug = post.Slug });
    }

    [HttpPost]
    [Authorize(Roles = RoleNames.Admin)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Unhide(int id)
    {
        var post = await _context.Posts
            .FirstOrDefaultAsync(existing => existing.Id == id);
        if (post is null || PostCategories.IsContact(post.Category))
        {
            return NotFound();
        }

        post.IsHidden = false;
        post.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        TempData["StatusMessage"] = "Post unhidden.";
        return RedirectToAction(nameof(Details), new { slug = post.Slug });
    }

    [HttpPost]
    [EnableRateLimiting(RateLimitPolicyNames.Comments)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddComment(
        string slug,
        [Bind(Prefix = "NewComment")] AddPostCommentViewModel model)
    {
        var userId = _userManager.GetUserId(User);
        if (string.IsNullOrWhiteSpace(userId))
        {
            return Challenge();
        }

        var post = await FindVisiblePostAsync(slug);
        if (post is null)
        {
            return NotFound();
        }

        if (!ModelState.IsValid)
        {
            SiteBranding.SetPostShareMetadata(ViewData, post, Url, _nutPlaceholders);
            return View(nameof(Details), await BuildPostDetailsViewModelAsync(post, model));
        }

        _context.PostComments.Add(new PostComment
        {
            PostId = post.Id,
            AuthorId = userId,
            Body = model.Body.Trim(),
            CreatedAt = DateTime.UtcNow
        });
        await _context.SaveChangesAsync();

        TempData["StatusMessage"] = "Comment posted.";
        return RedirectToAction(nameof(Details), new { slug = post.Slug });
    }

    [HttpPost]
    [EnableRateLimiting(RateLimitPolicyNames.Comments)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ReplyComment(
        int id,
        AddPostCommentViewModel model)
    {
        var userId = _userManager.GetUserId(User);
        if (string.IsNullOrWhiteSpace(userId))
        {
            return Challenge();
        }

        var parent = await _context.PostComments
            .AsNoTracking()
            .Include(comment => comment.Post)
            .FirstOrDefaultAsync(comment => comment.Id == id);
        if (parent is null)
        {
            return NotFound();
        }

        if (!parent.Post.IsPublished)
        {
            var authorizationResult =
                await _authorizationService.AuthorizeAsync(
                    User,
                    parent.Post,
                    PolicyNames.PostOwnerOrAdmin);
            if (!authorizationResult.Succeeded)
            {
                return Forbid();
            }
        }

        if (parent.ParentId is not null)
        {
            return BadRequest();
        }

        if (!ModelState.IsValid)
        {
            TempData["ErrorMessage"] = "A reply is required.";
            return RedirectToAction(
                nameof(Details),
                new { slug = parent.Post.Slug });
        }

        _context.PostComments.Add(new PostComment
        {
            PostId = parent.PostId,
            ParentId = parent.Id,
            AuthorId = userId,
            Body = model.Body.Trim(),
            CreatedAt = DateTime.UtcNow
        });
        await _context.SaveChangesAsync();

        TempData["StatusMessage"] = "Reply posted.";
        return RedirectToAction(
            nameof(Details),
            new { slug = parent.Post.Slug });
    }

    [HttpGet]
    public async Task<IActionResult> EditComment(int id)
    {
        var comment = await _context.PostComments
            .AsNoTracking()
            .Include(existing => existing.Post)
            .FirstOrDefaultAsync(existing => existing.Id == id);
        if (comment is null)
        {
            return NotFound();
        }

        if (!CanManageComment(comment))
        {
            return Forbid();
        }

        return View(new EditPostCommentViewModel
        {
            Id = comment.Id,
            PostSlug = comment.Post.Slug,
            Body = comment.Body
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditComment(
        int id,
        EditPostCommentViewModel model)
    {
        var comment = await _context.PostComments
            .Include(existing => existing.Post)
            .FirstOrDefaultAsync(existing => existing.Id == id);
        if (comment is null)
        {
            return NotFound();
        }

        if (!CanManageComment(comment))
        {
            return Forbid();
        }

        if (!ModelState.IsValid)
        {
            model.Id = id;
            model.PostSlug = comment.Post.Slug;
            return View(model);
        }

        comment.Body = model.Body.Trim();
        comment.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        TempData["StatusMessage"] = "Comment updated.";
        return RedirectToAction(nameof(Details), new { slug = comment.Post.Slug });
    }

    [HttpGet]
    public async Task<IActionResult> DeleteComment(int id)
    {
        var comment = await _context.PostComments
            .AsNoTracking()
            .Include(existing => existing.Author)
            .Include(existing => existing.Post)
            .FirstOrDefaultAsync(existing => existing.Id == id);
        if (comment is null)
        {
            return NotFound();
        }

        if (!CanManageComment(comment))
        {
            return Forbid();
        }

        return View(comment);
    }

    [HttpPost, ActionName("DeleteComment")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteCommentConfirmed(int id)
    {
        var comment = await _context.PostComments
            .Include(existing => existing.Post)
            .FirstOrDefaultAsync(existing => existing.Id == id);
        if (comment is null)
        {
            return NotFound();
        }

        if (!CanManageComment(comment))
        {
            return Forbid();
        }

        var slug = comment.Post.Slug;
        _context.PostComments.Remove(comment);
        await _context.SaveChangesAsync();

        TempData["StatusMessage"] = "Comment deleted.";
        return RedirectToAction(nameof(Details), new { slug });
    }

    [HttpPost]
    [EnableRateLimiting(RateLimitPolicyNames.Comments)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleLike(
        string slug,
        string? from,
        string? scope,
        string? sort,
        string? status,
        string? gallery,
        bool showHidden = false)
    {
        var userId = _userManager.GetUserId(User);
        if (string.IsNullOrWhiteSpace(userId))
        {
            return Challenge();
        }

        var post = await FindVisiblePostAsync(slug);
        if (post is null)
        {
            return NotFound();
        }

        var existing = await _context.PostLikes.FirstOrDefaultAsync(like =>
            like.PostId == post.Id && like.UserId == userId);
        if (existing is null)
        {
            _context.PostLikes.Add(new PostLike
            {
                PostId = post.Id,
                UserId = userId,
                CreatedAt = DateTime.UtcNow
            });
        }
        else
        {
            _context.PostLikes.Remove(existing);
        }

        await _context.SaveChangesAsync();
        if (string.Equals(from, "index", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToAction(
                nameof(Index),
                new
                {
                    scope,
                    sort,
                    status,
                    gallery,
                    showHidden = showHidden ? true : (bool?)null
                });
        }

        return RedirectToAction(nameof(Details), new { slug = post.Slug });
    }

    [HttpPost]
    [EnableRateLimiting(RateLimitPolicyNames.Comments)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleCommentLike(int id)
    {
        var userId = _userManager.GetUserId(User);
        if (string.IsNullOrWhiteSpace(userId))
        {
            return Challenge();
        }

        var comment = await _context.PostComments
            .Include(existing => existing.Post)
            .FirstOrDefaultAsync(existing => existing.Id == id);
        if (comment is null)
        {
            return NotFound();
        }

        if (!comment.Post.IsPublished)
        {
            var authorizationResult =
                await _authorizationService.AuthorizeAsync(
                    User,
                    comment.Post,
                    PolicyNames.PostOwnerOrAdmin);
            if (!authorizationResult.Succeeded)
            {
                return Forbid();
            }
        }

        var existing = await _context.PostCommentLikes
            .FirstOrDefaultAsync(like =>
                like.PostCommentId == comment.Id && like.UserId == userId);
        if (existing is null)
        {
            _context.PostCommentLikes.Add(new PostCommentLike
            {
                PostCommentId = comment.Id,
                UserId = userId,
                CreatedAt = DateTime.UtcNow
            });
        }
        else
        {
            _context.PostCommentLikes.Remove(existing);
        }

        await _context.SaveChangesAsync();
        return RedirectToAction(
            nameof(Details),
            new { slug = comment.Post.Slug });
    }


    // GET: /Posts/Create
    public async Task<IActionResult> Create()
    {
        var isVerified = (await _authorizationService.AuthorizeAsync(
            User,
            PolicyNames.VerifiedEmail)).Succeeded;
        var currentUser = await _userManager.GetUserAsync(User);
        ViewData["CanCreatePost"] = UserWriteAccess.CanWriteContent(currentUser);
        ViewData["IsBlocked"] = currentUser?.IsBlocked == true;
        return View(new CreatePostViewModel
        {
            Sections = [new PostSectionFormModel()]
        });
    }

    // POST: /Posts/Create
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(
        CreatePostViewModel model,
        CancellationToken cancellationToken)
    {
        ViewData["CanCreatePost"] = true;
        var userId = _userManager.GetUserId(User);
        model.Sections ??= [];

        if (string.IsNullOrWhiteSpace(userId))
        {
            return Challenge();
        }

        if (model.Category == PostCategory.Contact)
        {
            ModelState.AddModelError(
                nameof(model.Category),
                "Contact messages must be sent from the Contact page.");
        }

        var slugAlreadyExists = await _context.Posts
            .AnyAsync(
                existingPost => existingPost.Slug == model.Slug,
                cancellationToken);

        if (slugAlreadyExists)
        {
            ModelState.AddModelError(
                nameof(model.Slug),
                "That URL slug is already being used."
            );
        }

        var sectionUploads = await ValidateSectionImagesAsync(
            model.Sections,
            ModelState,
            cancellationToken);
        PostSectionEditor.Validate(
            model.Sections,
            ModelState,
            existing: new Dictionary<int, PostSection>());

        ImageValidationResult? imageValidation = null;

        if (model.FeaturedImage is { Length: > 0 })
        {
            imageValidation = await ImageUploadValidator.ValidateAsync(
                model.FeaturedImage,
                cancellationToken);

            if (!imageValidation.IsValid)
            {
                ModelState.AddModelError(
                    nameof(model.FeaturedImage),
                    imageValidation.ErrorMessage!);
            }
        }

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var uploadedImages = await UploadImagesAsync(
            model.FeaturedImage is { Length: > 0 }
                ? model.FeaturedImage
                : null,
            imageValidation,
            sectionUploads,
            cancellationToken);

        if (uploadedImages.RateLimited)
        {
            return StatusCode(
                StatusCodes.Status429TooManyRequests,
                "Too many image uploads. Please try again later.");
        }

        var post = new Post
        {
            Title = model.Title,
            Slug = model.Slug,
            Summary = model.Summary,
            ImagePath = uploadedImages.Featured?.PublicUrl,
            ImageObjectKey = uploadedImages.Featured?.ObjectKey,
            Category = model.Category,
            IsPublished = model.IsPublished,
            ShowTableOfContents = model.ShowTableOfContents,
            AuthorId = userId,
            CreatedAt = DateTime.UtcNow
        };
        PostSectionEditor.Apply(
            post,
            model.Sections,
            uploadedImages.Sections,
            removed: []);

        _context.Posts.Add(post);

        try
        {
            await _context.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            await DeleteUploadedImagesAsync(
                uploadedImages,
                "compensating for a failed post creation");

            throw;
        }

        return RedirectToAction(nameof(Index));
    }

    // GET: /Posts/Edit/5
    public async Task<IActionResult> Edit(int? id)
    {
        if (id is null)
        {
            return NotFound();
        }

        var post = await _context.Posts
            .AsNoTracking()
            .Include(post => post.Author)
            .Include(post => post.Sections)
            .FirstOrDefaultAsync(post => post.Id == id);

        if (post is null)
        {
            return NotFound();
        }

        var authorizationResult =
            await _authorizationService.AuthorizeAsync(
                User,
                post,
                PolicyNames.PostOwnerOrAdmin);

        if (!authorizationResult.Succeeded)
        {
            return Forbid();
        }

        if (PostCategories.IsContact(post.Category))
        {
            return NotFound();
        }

        return View(new EditPostViewModel
        {
            Id = post.Id,
            Title = post.Title,
            Slug = post.Slug,
            Summary = post.Summary,
            Sections = SectionForms(post),
            CurrentImagePath = post.ImagePath,
            Category = post.Category,
            IsPublished = post.IsPublished,
            ShowTableOfContents = post.ShowTableOfContents
        });
    }

    // POST: /Posts/Edit/5
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(
        int id,
        EditPostViewModel model,
        CancellationToken cancellationToken)
    {
        if (id != model.Id)
        {
            return BadRequest();
        }

        model.Sections ??= [];

        var existingPost = await _context.Posts
            .Include(post => post.Author)
            .Include(post => post.Sections)
            .FirstOrDefaultAsync(
                post => post.Id == id,
                cancellationToken);

        if (existingPost is null)
        {
            return NotFound();
        }

        var authorizationResult =
            await _authorizationService.AuthorizeAsync(
                User,
                existingPost,
                PolicyNames.PostOwnerOrAdmin);

        if (!authorizationResult.Succeeded)
        {
            return Forbid();
        }

        if (PostCategories.IsContact(existingPost.Category))
        {
            return NotFound();
        }

        model.CurrentImagePath = existingPost.ImagePath;
        var existingSections = existingPost.Sections
            .ToDictionary(section => section.Id);
        RestoreSectionImages(model.Sections, existingSections);

        var slugAlreadyExists = await _context.Posts
            .AnyAsync(
                post =>
                    post.Slug == model.Slug &&
                    post.Id != model.Id,
                cancellationToken);

        if (slugAlreadyExists)
        {
            ModelState.AddModelError(
                nameof(model.Slug),
                "That URL slug is already being used."
            );
        }

        if (model.FeaturedImage is { Length: > 0 } &&
            model.RemoveFeaturedImage)
        {
            ModelState.AddModelError(
                nameof(model.FeaturedImage),
                "Choose a replacement image or remove the current image, not both.");
        }

        var sectionUploads = await ValidateSectionImagesAsync(
            model.Sections,
            ModelState,
            cancellationToken);
        PostSectionEditor.Validate(
            model.Sections,
            ModelState,
            existingSections);

        ImageValidationResult? imageValidation = null;

        if (model.FeaturedImage is { Length: > 0 })
        {
            imageValidation = await ImageUploadValidator.ValidateAsync(
                model.FeaturedImage,
                cancellationToken);

            if (!imageValidation.IsValid)
            {
                ModelState.AddModelError(
                    nameof(model.FeaturedImage),
                    imageValidation.ErrorMessage!);
            }
        }

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var previousObjectKey = existingPost.ImageObjectKey;
        var uploadedImages = await UploadImagesAsync(
            model.FeaturedImage is { Length: > 0 }
                ? model.FeaturedImage
                : null,
            imageValidation,
            sectionUploads,
            cancellationToken);

        if (uploadedImages.RateLimited)
        {
            return StatusCode(
                StatusCodes.Status429TooManyRequests,
                "Too many image uploads. Please try again later.");
        }

        existingPost.Title = model.Title;
        existingPost.Slug = model.Slug;
        existingPost.Summary = model.Summary;
        existingPost.Category = model.Category;
        existingPost.IsPublished = model.IsPublished;
        existingPost.ShowTableOfContents = model.ShowTableOfContents;
        existingPost.UpdatedAt = DateTime.UtcNow;

        if (uploadedImages.Featured is not null)
        {
            existingPost.ImagePath = uploadedImages.Featured.PublicUrl;
            existingPost.ImageObjectKey = uploadedImages.Featured.ObjectKey;
        }
        else if (model.RemoveFeaturedImage)
        {
            existingPost.ImagePath = null;
            existingPost.ImageObjectKey = null;
        }

        var removedSections = new List<PostSection>();
        var replacedSectionKeys = PostSectionEditor.Apply(
            existingPost,
            model.Sections,
            uploadedImages.Sections,
            removedSections);
        foreach (var removedSection in removedSections)
        {
            _context.PostSections.Remove(removedSection);
        }

        try
        {
            await _context.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            await DeleteUploadedImagesAsync(
                uploadedImages,
                "compensating for a failed post update");

            throw;
        }

        if (!string.IsNullOrWhiteSpace(previousObjectKey) &&
            (uploadedImages.Featured is not null ||
             model.RemoveFeaturedImage))
        {
            await DeleteImageBestEffortAsync(
                previousObjectKey,
                "cleaning up a replaced or removed featured image");
        }

        foreach (var objectKey in replacedSectionKeys)
        {
            await DeleteImageBestEffortAsync(
                objectKey,
                "cleaning up a replaced or removed section photo");
        }

        return RedirectToAction(nameof(Index));
    }

    // GET: /Posts/Delete/5
    public async Task<IActionResult> Delete(int? id)
    {
        if (id is null)
        {
            return NotFound();
        }

        var post = await _context.Posts
            .AsNoTracking()
            .Include(post => post.Author)
            .FirstOrDefaultAsync(post => post.Id == id);

        if (post is null)
        {
            return NotFound();
        }

        var authorizationResult =
            await _authorizationService.AuthorizeAsync(
                User,
                post,
                PolicyNames.PostOwnerOrAdmin);

        return authorizationResult.Succeeded
            ? View(post)
            : Forbid();
    }

    // POST: /Posts/Delete/5
    [HttpPost, ActionName("Delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteConfirmed(
        int id,
        CancellationToken cancellationToken)
    {
        var post = await _context.Posts
            .Include(post => post.Author)
            .Include(post => post.Sections)
            .FirstOrDefaultAsync(
                post => post.Id == id,
                cancellationToken);

        if (post is null)
        {
            return NotFound();
        }

        var authorizationResult =
            await _authorizationService.AuthorizeAsync(
                User,
                post,
                PolicyNames.PostOwnerOrAdmin);

        if (!authorizationResult.Succeeded)
        {
            return Forbid();
        }

        var objectKeys = post.Sections
            .Select(section => section.ImageObjectKey)
            .Prepend(post.ImageObjectKey)
            .Where(objectKey => !string.IsNullOrWhiteSpace(objectKey))
            .Select(objectKey => objectKey!)
            .ToList();

        _context.Posts.Remove(post);
        await _context.SaveChangesAsync(cancellationToken);

        foreach (var objectKey in objectKeys)
        {
            await DeleteImageBestEffortAsync(
                objectKey,
                "cleaning up a deleted post");
        }

        return RedirectToAction(nameof(Index));
    }

    private sealed record SectionImageUpload(
        int Index,
        IFormFile File,
        ImageValidationResult Validation);

    private sealed record ImageUploadBatch(
        bool RateLimited,
        StoredImage? Featured,
        IReadOnlyDictionary<int, StoredImage> Sections)
    {
        public IEnumerable<StoredImage> All
        {
            get
            {
                if (Featured is not null)
                {
                    yield return Featured;
                }

                foreach (var section in Sections.Values)
                {
                    yield return section;
                }
            }
        }
    }

    private static List<PostSectionFormModel> SectionForms(Post post)
    {
        var sections = post.Sections
            .OrderBy(section => section.SortOrder)
            .ThenBy(section => section.Id)
            .Select(section => new PostSectionFormModel
            {
                Id = section.Id,
                Heading = section.Heading,
                Body = section.Body,
                ImageCaption = section.ImageCaption,
                CurrentImagePath = section.ImagePath
            })
            .ToList();

        if (sections.Count == 0)
        {
            sections.Add(new PostSectionFormModel
            {
                Body = post.Content
            });
        }

        return sections;
    }

    private static void RestoreSectionImages(
        IEnumerable<PostSectionFormModel> sections,
        IReadOnlyDictionary<int, PostSection> existing)
    {
        foreach (var section in sections)
        {
            if (section.Id is int id &&
                existing.TryGetValue(id, out var stored))
            {
                section.CurrentImagePath = stored.ImagePath;
            }
        }
    }

    private async Task<List<SectionImageUpload>> ValidateSectionImagesAsync(
        IReadOnlyList<PostSectionFormModel> sections,
        Microsoft.AspNetCore.Mvc.ModelBinding.ModelStateDictionary modelState,
        CancellationToken cancellationToken)
    {
        var uploads = new List<SectionImageUpload>();

        for (var index = 0; index < sections.Count; index++)
        {
            var file = sections[index].Image;
            if (file is not { Length: > 0 })
            {
                continue;
            }

            var validation = await ImageUploadValidator.ValidateAsync(
                file,
                cancellationToken,
                "section photo");

            if (!validation.IsValid)
            {
                modelState.AddModelError(
                    $"Sections[{index}].Image",
                    validation.ErrorMessage!);
                continue;
            }

            uploads.Add(new SectionImageUpload(index, file, validation));
        }

        return uploads;
    }

    private async Task<ImageUploadBatch> UploadImagesAsync(
        IFormFile? featuredImage,
        ImageValidationResult? featuredValidation,
        IReadOnlyList<SectionImageUpload> sectionImages,
        CancellationToken cancellationToken)
    {
        var uploaded = new List<StoredImage>();
        var sections = new Dictionary<int, StoredImage>();

        try
        {
            StoredImage? featured = null;
            if (featuredImage is not null)
            {
                featured = await UploadOneAsync(
                    featuredImage,
                    featuredValidation!,
                    uploaded,
                    cancellationToken);
                if (featured is null)
                {
                    return new ImageUploadBatch(
                        true,
                        null,
                        new Dictionary<int, StoredImage>());
                }
            }

            foreach (var sectionImage in sectionImages)
            {
                var uploadedSection = await UploadOneAsync(
                    sectionImage.File,
                    sectionImage.Validation,
                    uploaded,
                    cancellationToken);
                if (uploadedSection is null)
                {
                    return new ImageUploadBatch(
                        true,
                        null,
                        new Dictionary<int, StoredImage>());
                }

                sections[sectionImage.Index] = uploadedSection;
            }

            return new ImageUploadBatch(false, featured, sections);
        }
        catch
        {
            await DeleteStoredImagesAsync(
                uploaded,
                "compensating for an image upload that failed partway");
            throw;
        }
    }

    private async Task<StoredImage?> UploadOneAsync(
        IFormFile file,
        ImageValidationResult validation,
        List<StoredImage> uploaded,
        CancellationToken cancellationToken)
    {
        using var lease = _imageUploadRateLimiter.Acquire(HttpContext);
        if (!lease.IsAcquired)
        {
            await DeleteStoredImagesAsync(
                uploaded,
                "compensating for an image upload that exceeded the rate limit");
            return null;
        }

        await using var imageStream = file.OpenReadStream();
        var image = await _imageStorage.UploadAsync(
            imageStream,
            validation.ContentType!,
            validation.FileExtension!,
            cancellationToken);
        uploaded.Add(image);
        return image;
    }

    private async Task DeleteUploadedImagesAsync(
        ImageUploadBatch uploadedImages,
        string operation)
    {
        await DeleteStoredImagesAsync(uploadedImages.All, operation);
    }

    private async Task DeleteStoredImagesAsync(
        IEnumerable<StoredImage> images,
        string operation)
    {
        foreach (var image in images)
        {
            await DeleteImageBestEffortAsync(image.ObjectKey, operation);
        }
    }

    private async Task DeleteImageBestEffortAsync(
        string objectKey,
        string operation)
    {
        try
        {
            await _imageStorage.DeleteAsync(
                objectKey,
                CancellationToken.None);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(
                exception,
                "Failed to delete image object {ObjectKey} while {Operation}.",
                objectKey,
                operation);
        }
    }

    private async Task<Post?> FindVisiblePostAsync(string slug)
    {
        var post = await _context.Posts
            .AsNoTracking()
            .Include(existing => existing.Author)
            .FirstOrDefaultAsync(existing => existing.Slug == slug);
        if (post is null)
        {
            return null;
        }

        if (PostCategories.IsContact(post.Category))
        {
            return User.IsInRole(RoleNames.Admin) ? post : null;
        }

        if (await CanViewPostAsync(post))
        {
            return post;
        }

        return null;
    }

    private async Task<bool> CanViewPostAsync(Post post)
    {
        if (PostVisibility.IsPubliclyListed(post))
        {
            return true;
        }

        if (User.Identity?.IsAuthenticated != true)
        {
            return false;
        }

        var authorizationResult = await _authorizationService.AuthorizeAsync(
            User,
            post,
            PolicyNames.PostOwnerOrAdmin);
        return authorizationResult.Succeeded;
    }

    private async Task<PostDetailsViewModel> BuildPostDetailsViewModelAsync(
        Post post,
        AddPostCommentViewModel? newComment = null)
    {
        var userId = _userManager.GetUserId(User);
        var currentUser = await _userManager.GetUserAsync(User);
        var isVerified = currentUser?.EmailConfirmed == true;
        var isAdmin = isVerified && User.IsInRole(RoleNames.Admin);
        var canWrite = UserWriteAccess.CanWriteContent(currentUser);
        var comments = await _context.PostComments
            .AsNoTracking()
            .Include(comment => comment.Author)
            .Include(comment => comment.Likes)
            .Where(comment => comment.PostId == post.Id)
            .OrderBy(comment => comment.CreatedAt)
            .ToListAsync();
        var likeCount = await _context.PostLikes
            .CountAsync(like => like.PostId == post.Id);
        var viewCount = await _context.PostViews
            .CountAsync(view => view.PostId == post.Id);
        var isLiked = !string.IsNullOrWhiteSpace(userId) &&
            await _context.PostLikes.AnyAsync(like =>
                like.PostId == post.Id && like.UserId == userId);

        return new PostDetailsViewModel
        {
            Post = post,
            IsContactMessage = PostCategories.IsContact(post.Category),
            CanComment = canWrite && !PostCategories.IsContact(post.Category),
            IsAuthenticated = User.Identity?.IsAuthenticated == true,
            CanManagePost = isVerified &&
                OwnerAccess.IsAdminOrOwner(
                    isAdmin,
                    userId,
                    post.AuthorId),
            CanModeratePost = isAdmin &&
                !PostCategories.IsContact(post.Category),
            CanLike = canWrite && !PostCategories.IsContact(post.Category),
            IsCurrentUserBlocked = currentUser?.IsBlocked == true,
            IsLikedByCurrentUser = isLiked,
            LikeCount = likeCount,
            ViewCount = viewCount,
            NewComment = newComment ?? new AddPostCommentViewModel(),
            Comments = PostCommentThreadMapper.Build(
                comments,
                isVerified ? userId : null,
                isAdmin,
                canReply: isVerified)
        };
    }

    private async Task RecordPostViewAsync(int postId)
    {
        var viewerKey = ViewerCookie.GetOrCreate(HttpContext);
        var alreadyViewed = await _context.PostViews.AnyAsync(view =>
            view.PostId == postId && view.ViewerKey == viewerKey);
        if (alreadyViewed)
        {
            return;
        }

        var userId = _userManager.GetUserId(User);
        _context.PostViews.Add(new PostView
        {
            PostId = postId,
            UserId = string.IsNullOrWhiteSpace(userId) ? null : userId,
            ViewerKey = viewerKey,
            CreatedAt = DateTime.UtcNow
        });

        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            _context.ChangeTracker.Clear();
        }
    }

    private bool CanManageComment(PostComment comment)
    {
        var userId = _userManager.GetUserId(User);
        return OwnerAccess.IsAdminOrOwner(
            User.IsInRole(RoleNames.Admin),
            userId,
            comment.AuthorId);
    }
}