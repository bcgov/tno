using System.Text.Json;
using TNO.Entities;

namespace TNO.API.Features;

/// <summary>Evaluates the subscriber feature settings without changing existing role permissions.</summary>
public static class SubscriberFeatures
{
    /// <summary>The setting containing the feature policies as a JSON object.</summary>
    public const string SettingName = "SubscriberFeatures";

    /// <summary>The supported feature identifiers.</summary>
    public static readonly string[] Keys = ["liveEvents", "aiAnalysis", "amAnalysis", "eveningOverview", "pressGallery"];

    /// <summary>Checks enabled state and role-or-user access. Missing policies preserve existing access.</summary>
    /// <param name="setting">The stored feature configuration, if configured.</param>
    /// <param name="feature">The feature identifier.</param>
    /// <param name="user">The current subscriber, including an impersonated user.</param>
    /// <returns>Whether this feature permits the user.</returns>
    public static bool Allows(Setting? setting, string feature, User user)
    {
        if (!Keys.Contains(feature) || !user.IsEnabled) return false;
        if (setting == null) return true;
        if (!setting.IsEnabled) return false;
        try
        {
            using var document = JsonDocument.Parse(setting.Value);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return false;
            if (!document.RootElement.TryGetProperty(feature, out var policy)) return true;
            if (policy.ValueKind != JsonValueKind.Object ||
                !policy.TryGetProperty("enabled", out var enabled) || enabled.ValueKind != JsonValueKind.True ||
                !policy.TryGetProperty("roles", out var roles) || roles.ValueKind != JsonValueKind.Array ||
                !policy.TryGetProperty("userIds", out var users) || users.ValueKind != JsonValueKind.Array)
                return false;
            var roleNames = roles.EnumerateArray().Select(r => r.GetString() ?? "").ToArray();
            var userIds = users.EnumerateArray().Select(u => u.GetInt32()).ToArray();
            var assignedRoles = user.Roles.Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(r => r.Trim().Trim('[', ']'));
            return (roleNames.Length == 0 && userIds.Length == 0) ||
                userIds.Contains(user.Id) || roleNames.Intersect(assignedRoles, StringComparer.OrdinalIgnoreCase).Any();
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            // Invalid configuration must not accidentally grant access.
            return false;
        }
    }
}
