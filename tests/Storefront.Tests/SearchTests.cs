using Storefront.Models.DAO;
using Storefront.Models.Enums;
using Storefront.Models.Inputs;
using Storefront.Repositories;
using Storefront.Services;

namespace Storefront.Tests;

public class SearchTests
{
    private static readonly HashSet<int> Categories = [1, 11];

    [Fact]
    public void EmptySearchSortsByDownloads()
    {
        var filters = ApplicationService.NormalizeSearch(new SearchInput(), Categories);

        Assert.Null(filters.Text);
        Assert.Null(filters.CategoryId);
        Assert.Empty(filters.Platforms);
        Assert.Equal(SearchSort.Downloads, filters.Sort);
        Assert.Equal(1, filters.Page);
    }

    [Fact]
    public void TextSearchSortsByRelevance()
    {
        var filters = ApplicationService.NormalizeSearch(new SearchInput { Q = "  photo editor " }, Categories);

        Assert.Equal("photo editor", filters.Text);
        Assert.Equal(SearchSort.Relevance, filters.Sort);
    }

    [Fact]
    public void RelevanceWithoutTextFallsBackToDownloads()
    {
        var filters = ApplicationService.NormalizeSearch(new SearchInput { Q = "   ", Sort = SearchSort.Relevance }, Categories);

        Assert.Null(filters.Text);
        Assert.Equal(SearchSort.Downloads, filters.Sort);
    }

    [Fact]
    public void LongTextIsCut()
    {
        var filters = ApplicationService.NormalizeSearch(new SearchInput { Q = new string('a', 500) }, Categories);

        Assert.Equal(ApplicationService.MaxSearchTextLength, filters.Text!.Length);
    }

    [Fact]
    public void UnknownCategoryLinuxAndBadPagesAreDropped()
    {
        var filters = ApplicationService.NormalizeSearch(new SearchInput
        {
            Category = 999,
            Platform = [TargetPlatform.MacOs, TargetPlatform.Linux, TargetPlatform.Windows, TargetPlatform.MacOs],
            Page = -3,
        }, Categories);

        Assert.Null(filters.CategoryId);
        Assert.Equal([TargetPlatform.Windows, TargetPlatform.MacOs], filters.Platforms);
        Assert.Equal(1, filters.Page);
    }

    [Fact]
    public void KnownCategoryIsKept()
    {
        var filters = ApplicationService.NormalizeSearch(new SearchInput { Category = 11 }, Categories);

        Assert.Equal(11, filters.CategoryId);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("   ", null)]
    [InlineData("'&|!:*()", null)]
    [InlineData("photo", "photo:*")]
    [InlineData("photo editor", "photo & editor:*")]
    [InlineData("Ação: ¡juegos! 2", "Ação & juegos & 2:*")]
    public void SearchTextBecomesASafePrefixQuery(string? text, string? expected)
    {
        Assert.Equal(expected, ApplicationRepository.ToPrefixTsQuery(text));
    }

    [Fact]
    public void QueryStringLeavesOutDefaults()
    {
        Assert.Equal("", new SearchFiltersDao().ToQueryString().Value ?? "");
        Assert.Equal("?q=photo", new SearchFiltersDao { Text = "photo", Sort = SearchSort.Relevance }.ToQueryString().Value);
    }

    [Fact]
    public void QueryStringCarriesEveryFilter()
    {
        var filters = new SearchFiltersDao
        {
            Text = "photo & video",
            CategoryId = 11,
            Platforms = [TargetPlatform.Windows, TargetPlatform.MacOs],
            Sort = SearchSort.Newest,
            Page = 2,
        };

        Assert.Equal("?q=photo%20%26%20video&category=11&platform=windows&platform=macos&sort=newest&page=2", filters.ToQueryString().Value);
    }

    [Fact]
    public void RemovingTheTextDropsTheRelevanceSort()
    {
        var filters = new SearchFiltersDao { Text = "photo", CategoryId = 1, Sort = SearchSort.Relevance };

        Assert.Equal("?category=1", (filters with { Text = null }).ToQueryString().Value);
    }
}
