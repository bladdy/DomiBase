namespace DomiBase.Application.Configuration;

/// <summary>
/// Switch que controla si las rutas /auth/v1 están mapeadas en el Runtime Plane.
/// Por defecto true: nuevos proyectos obtienen esquema auth y endpoints /auth/v1.
/// Al false: las rutas desaparecen (404) igual que el resto de módulos latentes.
/// </summary>
public static class AuthModule
{
    public const string ConfigurationKey = "DOMIBASE_ENABLE_AUTH";

    /// <summary>
    /// Auth is enabled unless the value is present and explicitly false. An absent or
    /// blank value keeps the supported default so existing deployments gain Auth without
    /// a configuration change.
    /// </summary>
    public static bool IsEnabled(string? rawValue)
    {
        if (string.IsNullOrWhiteSpace(rawValue))
        {
            return true;
        }

        return bool.TryParse(rawValue.Trim(), out var enabled) && enabled;
    }
}