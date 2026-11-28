using Storefront.Models.Enums;

namespace Storefront.Models.Inputs;

/// <summary>The store search page's query string: <c>/Search?q=...&amp;category=...&amp;platform=...&amp;sort=...&amp;page=...</c>.</summary>
public class SearchInput
{
    /// <summary>Words to find in the name, elevator pitch or description.</summary>
    public string? Q { get; set; }

    /// <summary>One category id, or none for all categories.</summary>
    public int? Category { get; set; }

    /// <summary>Platforms ticked; an application matches if it has a binary for any of them.</summary>
    public List<TargetPlatform> Platform { get; set; } = [];

    public SearchSort? Sort { get; set; }

    /// <summary>1-based page number.</summary>
    public int? Page { get; set; }
}
