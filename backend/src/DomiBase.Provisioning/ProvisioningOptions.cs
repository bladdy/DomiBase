namespace DomiBase.Provisioning;

/// <summary>
/// Privileged connection settings used only by the provisioning pipeline.
/// This connection is never exposed to the Runtime or to clients.
/// </summary>
public sealed class ProvisioningOptions
{
    public required string ConnectionString { get; init; }

    /// <summary>Maintenance database used to run <c>CREATE DATABASE</c> (cannot run inside a transaction).</summary>
    public string AdminDatabase { get; init; } = "postgres";

    /// <summary>
    /// When disabled (default), provisioning skips the retired <c>auth</c> schema.
    /// The <c>anon</c>/<c>authenticated</c> roles are still created because they are
    /// RLS policy targets, not end-user authentication.
    /// </summary>
    public bool EnableLegacyModules { get; init; }
}
