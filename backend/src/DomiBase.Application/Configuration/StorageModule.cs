namespace DomiBase.Application.Configuration;

/// <summary>
/// Switch que controla si las rutas de Storage (/storage/v1 y los buckets de la
/// Control Plane) están mapeadas. Es independiente de DOMIBASE_ENABLE_LEGACY_MODULES:
/// Storage es superficie soportada con su propio interruptor.
/// </summary>
/// <remarks>
/// El valor por defecto es apagado (opt-in): solo un valor explícito "true" lo activa,
/// porque habilitarlo expone una superficie Runtime nueva respaldada por filesystem.
/// </remarks>
public static class StorageModule
{
    public const string ConfigurationKey = "DOMIBASE_ENABLE_STORAGE";

    public static bool IsEnabled(string? rawValue) =>
        !string.IsNullOrWhiteSpace(rawValue) &&
        bool.TryParse(rawValue.Trim(), out var enabled) &&
        enabled;
}
