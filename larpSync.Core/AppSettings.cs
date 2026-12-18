using System.Text.Json;
using larpSync.Core.Input;

namespace larpSync.Core;

// saved in %LOCALAPPDATA%\larpSync\settings.json
public sealed class AppSettings
{
    public string ArmaAddress { get; set; } = "";
    public string ArmaKey { get; set; } = "";
    public bool AutoConnect { get; set; }

    public bool MinimizeToTray { get; set; }

    // if its empty we read it from dcs
    public string PilotName { get; set; } = "";
    // turn off if you're on a dcs server
    public bool SyncOnThisPc { get; set; } = true;

    public RadioSettings[] Radios { get; set; } =
        Enumerable.Range(0, 6).Select(i => new RadioSettings { MHz = 60 + i }).ToArray();

    public static string FilePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "larpSync", "settings.json");

    private static AppSettings? _current;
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

    // 1 to 6
    public RadioSettings Radio(int n)
    {
        if (Radios.Length < 6)
            Radios = Radios.Concat(Enumerable.Range(Radios.Length, 6 - Radios.Length)
                .Select(i => new RadioSettings { MHz = 60 + i })).ToArray();
        return Radios[Math.Clamp(n, 1, 6) - 1];
    }

    // returns false if it couldnt save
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

public sealed class RadioSettings
{
    public double MHz { get; set; } = 60;
    public double Volume { get; set; } = 1.0;
    // -1 left, 0 both, 1 right
    public int Ear { get; set; }
    // null if its not bound
    public InputBind? Ptt { get; set; }
}
