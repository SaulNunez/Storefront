namespace Storefront.Models.Enums;

/// <summary>How the store's search page orders its results.</summary>
public enum SearchSort
{
    /// <summary>Best text match first. Only offered when there is search text.</summary>
    Relevance,
    Downloads,
    Newest
}
