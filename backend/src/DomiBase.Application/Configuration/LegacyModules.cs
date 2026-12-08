namespace DomiBase.Application.Configuration;

/// <summary>
/// Single switch for capabilities that are no longer part of the supported product
/// surface (Auth, Storage, Functions, Realtime, SQL, migrations, extensions, backups
/// and audit). When disabled, the host does not map their routes at all, so they
/// answer <c>404</c> instead of leaking that the capability exists.
/// </summary>
/// <remarks>
/// The default is disabled. The flag exists to keep enabling the old code for legacy
/// test runs and historical verification without making it part of the product.
/// </remarks>
public static class LegacyModules
{
    public const string ConfigurationKey = "DOMIBASE_ENABLE_LEGACY_MODULES";

    public static bool IsEnabled(string? rawValue) =>
        !string.IsNullOrWhiteSpace(rawValue) &&
        bool.TryParse(rawValue.Trim(), out var enabled) &&
        enabled;
}
