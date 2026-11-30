using Microsoft.AspNetCore.Http;
using Storefront.Models.Enums;

namespace Storefront.Models.DAO;

/// <summary>
/// A search after the service has cleaned it up: unknown categories and Linux dropped, text trimmed,
/// the default sort picked. Every filter state is a URL, so the page builds its links with <c>with</c>.
/// </summary>
public record SearchFiltersDao
{
    public string? Text { get; init; }
    public int? CategoryId { get; init; }
    public IReadOnlyList<TargetPlatform> Platforms { get; init; } = [];
    public SearchSort Sort { get; init; } = SearchSort.Downloads;
    public int Page { get; init; } = 1;

    /// <summary>The sort used when none is asked for: relevance while there is text, otherwise downloads.</summary>
    public SearchSort DefaultSort => Text is null ? SearchSort.Downloads : SearchSort.Relevance;

    /// <summary>The query string for these filters, leaving out anything at its default.</summary>
    public QueryString ToQueryString()
    {
        var values = new List<KeyValuePair<string, string?>>();
        if (Text is not null)
        {
            values.Add(new("q", Text));
        }
        if (CategoryId is not null)
        {
            values.Add(new("category", CategoryId.Value.ToString()));
        }
        foreach (var platform in Platforms)
        {
            values.Add(new("platform", platform.ToString().ToLowerInvariant()));
        }
        // Relevance means nothing without text, so it is dropped along with the text.
        if (Sort != DefaultSort && !(Sort == SearchSort.Relevance && Text is null))
        {
            values.Add(new("sort", Sort.ToString().ToLowerInvariant()));
        }
        if (Page > 1)
        {
            values.Add(new("page", Page.ToString()));
        }
        return QueryString.Create(values);
    }
}

public record SearchResultsDao
{
    public required SearchFiltersDao Filters { get; init; }
    public required List<ApplicationCardDao> Results { get; init; }
    public required int TotalCount { get; init; }
    public required int PageSize { get; init; }
    /// <summary>Every category, for the filter list.</summary>
    public required List<AppCategoriesDao> Categories { get; init; }

    public int TotalPages => Math.Max(1, (TotalCount + PageSize - 1) / PageSize);
    public string? CategoryName => Categories.FirstOrDefault(c => c.Id == Filters.CategoryId)?.Name;
}
