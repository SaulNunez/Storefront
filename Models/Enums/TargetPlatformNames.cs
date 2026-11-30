namespace Storefront.Models.Enums;

public static class TargetPlatformNames
{
    /// <summary>The name the store shows for a platform.</summary>
    public static string DisplayName(this TargetPlatform platform) => platform switch
    {
        TargetPlatform.MacOs => "Mac",
        _ => platform.ToString(),
    };
}
