using Microsoft.EntityFrameworkCore;
using Storefront.Models;
using Storefront.Models.DAO;
using Storefront.Models.Exceptions;
using Storefront.Models.Enums;
using Storefront.Models.Inputs;
using Storefront.Repositories;

namespace Storefront.Services;

public interface IApplicationService
{
    ApplicationDao CreateApplication(ApplicationInput applicationInput, string userId);
    ApplicationDao GetApplication(Guid id);
    List<ApplicationDao> GetLatestApplications(int maxLength = 10);
    List<ApplicationDao> GetMostPopularApplications(int maxLength = 10);
    HomeScreenDao GetHomeScreenData();
    Task<List<ApplicationDao>> GetDeveloperApplications(string userId, int take = 10, int skip = 0);
    ApplicationDao GetDeveloperApplication(Guid applicationId, string userId);
    Task<ApplicationDao> UploadApplicationIcon(Guid applicationId, string userId, Stream stream, string contentType);
    Task<SearchResultsDao> SearchApplications(SearchInput input);
}

public class ApplicationService(
    IApplicationRepository applicationRepository,
    IAppCategoryRepository appCategoryRepository,
    IApplicationObjectStorageRepository applicationObjectStorage,
    IConfiguration configuration) : IApplicationService
{
    private const string ApplicationBucket = "application";

    public const int SearchPageSize = 24;
    public const int MaxSearchTextLength = 100;
    private const int MaxSearchPage = 10_000;

    public ApplicationDao GetApplication(Guid id)
    {
        var application = applicationRepository.GetApplication(id) ?? throw new NotFoundException($"Application with ID {id} not found!");
        return ApplicationDao.FromEntity(application);
    }

    public HomeScreenDao GetHomeScreenData()
    {
        var mostPopularApplications = GetMostPopularApplications(10);
        var latestApplications = GetLatestApplications(10);

        return new HomeScreenDao
        {
            MostPopularApplications = mostPopularApplications,
            LatestApplications = latestApplications
        };
    }

    public List<ApplicationDao> GetLatestApplications(int maxLength = 10)
    {
        return applicationRepository.GetLatestApplications(maxLength).Select(ApplicationDao.MapFromEntity).ToList();
    }

    public List<ApplicationDao> GetMostPopularApplications(int maxLength = 10)
    {
        return applicationRepository.GetMostPopularApplications(maxLength).Select(ApplicationDao.MapFromEntity).ToList();
    }

    public ApplicationDao CreateApplication(ApplicationInput applicationInput, string userId)
    {
        if (!appCategoryRepository.CategoryExists(applicationInput.CategoryId))
        {
            throw new ArgumentException($"Category {applicationInput.CategoryId} does not exist.", nameof(applicationInput));
        }

        var application = new Models.Application
        {
            Name = applicationInput.ApplicationName,
            Description = applicationInput.ApplicationDescription,
            ElevatorPitch = applicationInput.ShortDescription,
            PhotoUrls = [],
            OwnerId = userId,
            CategoryId = applicationInput.CategoryId,
            CreatedAt = DateTimeOffset.UtcNow
        };

        return ApplicationDao.FromEntity(applicationRepository.CreateApplication(application));
    }

    public async Task<List<ApplicationDao>> GetDeveloperApplications(string userId, int take = 10, int skip = 0)
    {
        return await applicationRepository.GetApplicationsByDeveloper(userId, take, skip).Select(ApplicationDao.MapFromEntity).ToListAsync();
    }

    public ApplicationDao GetDeveloperApplication(Guid applicationId, string userId)
    {
        return ApplicationDao.FromEntity(GetOwnedApplication(applicationId, userId));
    }

    public async Task<ApplicationDao> UploadApplicationIcon(Guid applicationId, string userId, Stream stream, string contentType)
    {
        var application = GetOwnedApplication(applicationId, userId);
        var publicUrl = GetPublicStorageUrl();
        var objectKey = $"{application.Id}/listing/icons/store_icon_512.png";
        await applicationObjectStorage.UploadAppIcon(ApplicationBucket, objectKey, stream, contentType);

        // The object key never changes, so a version query string makes browsers and CDNs pick up a replaced icon.
        application.StoreIconUrl = $"{publicUrl}/{objectKey}?v={DateTimeOffset.UtcNow.ToUnixTimeSeconds()}";
        return ApplicationDao.FromEntity(applicationRepository.UpdateApplication(application));
    }

    public async Task<SearchResultsDao> SearchApplications(SearchInput input)
    {
        var categories = await appCategoryRepository.GetAllAppCategories().Select(AppCategoriesDao.MapFromEntity).ToListAsync();
        var filters = NormalizeSearch(input, categories.Select(c => c.Id).ToHashSet());

        var matches = applicationRepository.SearchApplications(filters.Text, filters.CategoryId, filters.Platforms, filters.Sort);
        var totalCount = await matches.CountAsync();
        var results = await matches
            .Skip((filters.Page - 1) * SearchPageSize)
            .Take(SearchPageSize)
            .Select(ApplicationCardDao.MapFromEntity)
            .ToListAsync();

        return new SearchResultsDao
        {
            Filters = filters,
            Results = results,
            TotalCount = totalCount,
            PageSize = SearchPageSize,
            Categories = categories,
        };
    }

    /// <summary>
    /// Cleans up a search from the query string. Anything the store can't search by is dropped rather than
    /// refused, since these come from links people share and edit: unknown categories, Linux (no Linux
    /// releases are accepted yet), relevance without text, and pages out of range.
    /// </summary>
    public static SearchFiltersDao NormalizeSearch(SearchInput input, IReadOnlySet<int> categoryIds)
    {
        var text = input.Q?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            text = null;
        }
        else if (text.Length > MaxSearchTextLength)
        {
            text = text[..MaxSearchTextLength].TrimEnd();
        }

        var filters = new SearchFiltersDao
        {
            Text = text,
            CategoryId = input.Category is int id && categoryIds.Contains(id) ? id : null,
            Platforms = input.Platform.Where(p => p != TargetPlatform.Linux).Distinct().Order().ToList(),
            Page = Math.Clamp(input.Page ?? 1, 1, MaxSearchPage),
        };

        var sort = input.Sort ?? filters.DefaultSort;
        if (sort == SearchSort.Relevance && text is null)
        {
            sort = SearchSort.Downloads;
        }
        return filters with { Sort = sort };
    }

    /// <summary>
    /// Loads an application for its owner. Someone else's application is reported as missing so its id is not leaked.
    /// </summary>
    private Models.Application GetOwnedApplication(Guid applicationId, string userId)
    {
        var application = applicationRepository.GetApplication(applicationId);
        if (application is null || application.OwnerId != userId)
        {
            throw new NotFoundException($"Application with ID {applicationId} not found!");
        }
        return application;
    }

    private string GetPublicStorageUrl()
    {
        var publicUrl = configuration["S3:PublicUrl"];
        if (string.IsNullOrWhiteSpace(publicUrl))
        {
            throw new InvalidOperationException("S3:PublicUrl is not configured, so uploaded icons cannot be linked.");
        }
        return publicUrl.TrimEnd('/');
    }
}
