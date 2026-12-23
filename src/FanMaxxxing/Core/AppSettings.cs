using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FanMaxxxing.Core;

public enum BackendKind
{
    /// <summary>Ventiladores reales con LibreHardwareMonitor y el driver PawnIO (incluido).</summary>
    Hardware,
    /// <summary>Nada real: temperaturas simuladas, para probar la app.</summary>
    Simulation,
}

/// <summary>
/// Lee el motor de forma tolerante: los ajustes de versiones antiguas pueden traer motores que ya no
/// existen («Auto», «Direct»…); en vez de dar el fichero por corrupto, pasan a <see cref="BackendKind.Hardware"/>.
/// </summary>
public sealed class LenientBackendKindConverter : JsonConverter<BackendKind>
{
    public override BackendKind Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String &&
            Enum.TryParse<BackendKind>(reader.GetString(), ignoreCase: true, out var kind) && Enum.IsDefined(kind))
            return kind;
        if (reader.TokenType is not (JsonTokenType.String or JsonTokenType.Number)) reader.Skip();
        return BackendKind.Hardware;
    }

    public override void Write(Utf8JsonWriter writer, BackendKind value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());
}

public enum AfterAction
{
    Nothing,
    Shutdown,
    Hibernate,
    Sleep,
}

public sealed class Stats
{
    public int TotalCooldowns { get; set; }
    public double TotalDegreesDropped { get; set; }
    public double BestDrop { get; set; }
    public int NightsSaved { get; set; }
    public double TotalCoolingSeconds { get; set; }
}

public sealed class AppSettings
{
    /// <summary>Versión del formato de ajustes. 0 = guardado por la 1.4.1 o anterior (no existía el campo).</summary>
    public const int CurrentVersion = 1;
    public int SettingsVersion { get; set; }

    // --- Enfriamiento ---
    public int DurationMinutes { get; set; } = 3;
    public AfterAction AfterAction { get; set; } = AfterAction.Nothing;
    public bool SmartStop { get; set; } = true;
    public double SmartStopCpuTemp { get; set; } = 45;
    public double SmartStopGpuTemp { get; set; } = 45;
    public int SmartStopMinSeconds { get; set; } = 90;
    public bool TurnOffDisplay { get; set; }

    // --- Apagado ---
    public const int MinPowerCountdown = 3;
    public const int MaxPowerCountdown = 120;
    /// <summary>Segundos entre que termina de enfriar y se apaga/hiberna/suspende (cancelable).</summary>
    public int PowerCountdownSeconds { get; set; } = 5;
    public bool ForceCloseApps { get; set; }

    // --- Motor ---
    [JsonConverter(typeof(LenientBackendKindConverter))]
    public BackendKind Backend { get; set; } = BackendKind.Hardware;
    /// <summary>Ventiladores (identificador de LibreHardwareMonitor) que no se ponen al 100 %, p. ej. una bomba.</summary>
    public List<string> ExcludedControlIds { get; set; } = new();

    // --- Extras ---
    public bool SoundEnabled { get; set; } = true;
    public bool ReducedAnimations { get; set; }
    /// <summary>Código de idioma (en, es, fr…) o null = el de Windows.</summary>
    public string? Language { get; set; }
    public bool CheckUpdates { get; set; } = true;
    /// <summary>La ventana de bienvenida (idioma + sonido) ya se mostró.</summary>
    public bool SetupDone { get; set; }

    // --- Atajo de teclado global ---
    /// <summary>Atajo global (funciona con la app cerrada gracias al vigía que arranca con Windows).</summary>
    public bool HotkeyEnabled { get; set; } = true;
    /// <summary>Combinación, p. ej. «Ctrl+Alt+F».</summary>
    public string Hotkey { get; set; } = HotkeyCombo.Default.ToString();
    /// <summary>Ya se ha contado que existe el atajo (en la bienvenida o con un aviso al actualizar).</summary>
    public bool HotkeyIntroShown { get; set; }

    public Stats Stats { get; set; } = new();

    public AppSettings Clone()
    {
        var json = JsonSerializer.Serialize(this, SettingsStore.JsonOptions);
        return JsonSerializer.Deserialize<AppSettings>(json, SettingsStore.JsonOptions) ?? new AppSettings();
    }

    /// <summary>
    /// Adapta los ajustes guardados por versiones anteriores. Los 30 s de espera antes de apagar eran el valor de
    /// serie y quedaban escritos en el fichero: pasan a los 5 s nuevos. Cualquier otro valor lo eligió el usuario.
    /// </summary>
    public void Migrate()
    {
        if (SettingsVersion < 1 && PowerCountdownSeconds == 30) PowerCountdownSeconds = 5;
        SettingsVersion = CurrentVersion;
    }

    /// <summary>Corrige valores fuera de rango (por si alguien edita el JSON a mano).</summary>
    public void Sanitize()
    {
        DurationMinutes = Math.Clamp(DurationMinutes, 1, 30);
        SmartStopCpuTemp = Math.Clamp(SmartStopCpuTemp, 25, 90);
        SmartStopGpuTemp = Math.Clamp(SmartStopGpuTemp, 25, 90);
        SmartStopMinSeconds = Math.Clamp(SmartStopMinSeconds, 30, 1800);
        PowerCountdownSeconds = Math.Clamp(PowerCountdownSeconds, MinPowerCountdown, MaxPowerCountdown);
        ExcludedControlIds ??= new();
        Stats ??= new();
        Hotkey = HotkeyCombo.ParseOrDefault(Hotkey).ToString();
        if (!Enum.IsDefined(Backend)) Backend = BackendKind.Hardware;
        if (!Enum.IsDefined(AfterAction)) AfterAction = AfterAction.Nothing;
    }
}

public static class SettingsStore
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        Converters = { new JsonStringEnumConverter() },
    };

    private static readonly object Sync = new();

    public static AppSettings Load()
    {
        lock (Sync)
        {
            try
            {
                if (File.Exists(AppPaths.SettingsFile))
                {
                    var json = File.ReadAllText(AppPaths.SettingsFile);
                    var s = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
                    s.Migrate();
                    s.Sanitize();
                    return s;
                }
            }
            catch (Exception ex)
            {
                Log.Error("No se pudieron leer los ajustes; se usan los de serie", ex);
                try
                {
                    File.Copy(AppPaths.SettingsFile, AppPaths.SettingsFile + ".corrupto", overwrite: true);
                }
                catch { /* ignorar */ }
            }
            var fresh = new AppSettings { SettingsVersion = AppSettings.CurrentVersion };
            fresh.Sanitize();
            return fresh;
        }
    }

    public static void Save(AppSettings settings)
    {
        lock (Sync)
        {
            try
            {
                settings.Sanitize();
                var json = JsonSerializer.Serialize(settings, JsonOptions);
                AppPaths.WriteAllTextAtomic(AppPaths.SettingsFile, json);
            }
            catch (Exception ex)
            {
                Log.Error("No se pudieron guardar los ajustes", ex);
            }
        }
    }
}
