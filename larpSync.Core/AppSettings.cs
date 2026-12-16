using System.Text.Json;
using larpSync.Core.Input;

namespace larpSync.Core;

/// <summary>
/// The app's saved settings, in %LOCALAPPDATA%\larpSync\settings.json. Use <see cref="Current"/> everywhere and
/// call <see cref="Save"/> after changing something.
/// </summary>
public sealed class AppSettings
{
    public string ArmaAddress { get; set; } = "";
    public string ArmaKey { get; set; } = "";
    public bool AutoConnect { get; set; }

    public bool MinimizeToTray { get; set; }

    /// <summary>Your DCS player name. Empty = read it from DCS automatically.</summary>
    public string PilotName { get; set; } = "";
    /// <summary>Run the DCS unit sync on this PC. Turn off when flying on a DCS multiplayer server.</summary>
    public bool SyncOnThisPc { get; set; } = true;

    /// <summary>Radios 1-6.</summary>
    public RadioSettings[] Radios { get; set; } =
        Enumerable.Range(0, 6).Select(i => new RadioSettings { MHz = 60 + i }).ToArray();

    public static string FilePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "larpSync", "settings.json");

    private static AppSettings? _current;
    /// <summary>The settings, loaded from disk the first time you use this.</summary>
    public static AppSettings Current => _current ??= Load();

    private static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
        }
        catch { }
        return new AppSettings();
    }

    /// <summary>Radio n (1-6), creating it if the saved file had fewer.</summary>
    public RadioSettings Radio(int n)
    {
        if (Radios.Length < 6)
            Radios = Radios.Concat(Enumerable.Range(Radios.Length, 6 - Radios.Length)
                .Select(i => new RadioSettings { MHz = 60 + i })).ToArray();
        return Radios[Math.Clamp(n, 1, 6) - 1];
    }

    /// <summary>Writes the settings to disk. Returns false if that failed.</summary>
    public bool Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            return true;
        }
        catch { return false; }
    }
}

/// <summary>One radio's saved settings.</summary>
public sealed class RadioSettings
{
    public double MHz { get; set; } = 60;
    public double Volume { get; set; } = 1.0;
    /// <summary>-1 left ear, 0 both, 1 right ear.</summary>
    public int Ear { get; set; }
    /// <summary>Push-to-talk (null = not bound).</summary>
    public InputBind? Ptt { get; set; }
}
