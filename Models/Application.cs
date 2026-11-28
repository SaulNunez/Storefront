using Microsoft.AspNetCore.Identity;
using NpgsqlTypes;

namespace Storefront.Models;

public class Application
{
    public Guid Id { get; set; }
    public required string Name { get; set; }
    public required string Description { get; set; }
    public required string ElevatorPitch { get; set; }
    public required List<string> PhotoUrls { get; set; } = [];
    public DateTimeOffset CreatedAt { get; set; }
    public long DownloadCount { get; set; }
    public List<Release> Releases { get; set; } = [];
    public List<Comment> Comments { get; set; } = [];
    public string? AndroidPackageName { get; set; }
    public IdentityUser? Owner { get; set; }
    public string OwnerId { get; set;}
    public string? StoreIconUrl { get; set; }
    public AppCategories Category { get; set; }
    public int CategoryId { get; set; }

    /// <summary>
    /// Full-text search over the name, elevator pitch and description, in that order of weight. Postgres computes
    /// and stores it on every insert and update (see <see cref="StorefrontDbContext"/>); never set it.
    /// </summary>
    public NpgsqlTsVector SearchVector { get; set; } = null!;
}