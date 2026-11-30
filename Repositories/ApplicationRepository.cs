using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Storefront.Models;
using Storefront.Models.Enums;

namespace Storefront.Repositories;

public interface IApplicationRepository
{
    Application CreateApplication(Application application);
    Application UpdateApplication(Application application);
    Application? GetApplication(Guid id);
    IQueryable<Application> GetLatestApplications(int maxLength = 10);
    IQueryable<Application> GetMostPopularApplications(int maxLength = 10);
    IQueryable<Application> GetApplicationsByDeveloper(string userId, int take = 10, int skip = 0);

    /// <summary>Adds one to the download count in a single UPDATE, so concurrent downloads aren't lost.</summary>
    Task IncrementDownloadCountAsync(Guid applicationId);

    /// <summary>
    /// Applications matching every filter given, in the order asked for. <paramref name="platforms"/> matches an
    /// application with an uploaded binary for any of them; an empty list matches all.
    /// </summary>
    IQueryable<Application> SearchApplications(string? text, int? categoryId, IReadOnlyCollection<TargetPlatform> platforms, SearchSort sort);
}

public class ApplicationRepository(StorefrontDbContext dbContext) : IApplicationRepository
{
    public IQueryable<Application> GetLatestApplications(int maxLength = 10)
    {
        return dbContext.Applications
            .Include(a => a.Releases)
            .ThenInclude(r => r.Variants)
            .OrderByDescending(a => a.CreatedAt)
            .Take(maxLength);
    }

    public IQueryable<Application> GetMostPopularApplications(int maxLength = 10)
    {
        return dbContext.Applications
            .Include(a => a.Releases)
            .ThenInclude(r => r.Variants)
            .OrderByDescending(a => a.DownloadCount)
            .ThenByDescending(a => a.CreatedAt)
            .Take(maxLength);
    }

    public Application? GetApplication(Guid id)
    {
        return dbContext.Applications
            .Include(a => a.Category)
            .Include(a => a.Releases)
            .ThenInclude(r => r.Variants)
            .FirstOrDefault(a => a.Id == id);
    }

    public Application CreateApplication(Application application)
    {
        dbContext.Applications.Add(application);
        dbContext.SaveChanges();
        return application;
    }

    public Application UpdateApplication(Application application)
    {
        dbContext.Applications.Update(application);
        dbContext.SaveChanges();
        return application;
    }

    public IQueryable<Application> GetApplicationsByDeveloper(string userId, int take = 10, int skip = 0)
    {
        return dbContext.Applications
            .Include(a => a.Releases)
            .ThenInclude(r => r.Variants)
            .Where(a => a.OwnerId == userId)
            .OrderByDescending(a => a.CreatedAt)
            .Skip(skip)
            .Take(take);
    }

    public async Task IncrementDownloadCountAsync(Guid applicationId)
    {
        await dbContext.Applications
            .Where(a => a.Id == applicationId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(a => a.DownloadCount, a => a.DownloadCount + 1));
    }

    public IQueryable<Application> SearchApplications(string? text, int? categoryId, IReadOnlyCollection<TargetPlatform> platforms, SearchSort sort)
    {
        IQueryable<Application> applications = dbContext.Applications;

        if (categoryId is not null)
        {
            applications = applications.Where(a => a.CategoryId == categoryId);
        }

        if (platforms.Count > 0)
        {
            var wanted = platforms.ToArray();
            applications = applications.Where(a => a.Releases.Any(r => wanted.Contains(r.Platform) && r.Variants.Any()));
        }

        var tsQuery = ToPrefixTsQuery(text);
        if (tsQuery is not null)
        {
            applications = applications.Where(a => a.SearchVector.Matches(EF.Functions.ToTsQuery("english", tsQuery)));
        }

        return (sort, tsQuery) switch
        {
            (SearchSort.Relevance, not null) => applications
                .OrderByDescending(a => a.SearchVector.Rank(EF.Functions.ToTsQuery("english", tsQuery)))
                .ThenByDescending(a => a.CreatedAt)
                .ThenBy(a => a.Id),
            (SearchSort.Newest, _) => applications
                .OrderByDescending(a => a.CreatedAt)
                .ThenBy(a => a.Id),
            _ => applications
                .OrderByDescending(a => a.DownloadCount)
                .ThenByDescending(a => a.CreatedAt)
                .ThenBy(a => a.Id),
        };
    }

    /// <summary>
    /// Turns what someone typed into a <c>to_tsquery</c> string that needs every word, with the last one also
    /// matching as a prefix so results show up while a word is half typed: <c>photo edit</c> becomes
    /// <c>photo &amp; edit:*</c>. Anything but letters and digits is dropped, so the query can't be malformed.
    /// Returns null when no words are left.
    /// </summary>
    public static string? ToPrefixTsQuery(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var words = Regex.Split(text, @"[^\p{L}\p{N}]+")
            .Where(w => w.Length > 0)
            .Take(10)
            .ToList();
        if (words.Count == 0)
        {
            return null;
        }

        words[^1] += ":*";
        return string.Join(" & ", words);
    }
}
