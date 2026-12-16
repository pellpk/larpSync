using System.Text.Json;
using larpSync.Core;

namespace larpSync.Server;

/// <summary>
/// larpSync for a DCS multiplayer server: runs the unit, weapon and map sync between the DCS server and the Arma
/// server, so each pilot's larpSync only has to do the radio. Settings live in larpsync-server.json next to the exe.
/// </summary>
public static class Program
{
    private static readonly object LogLock = new object();
    private static string logFile = "";

    public static async Task<int> Main()
    {
        string folder = AppContext.BaseDirectory;
        string configFile = Path.Combine(folder, "larpsync-server.json");
        logFile = Path.Combine(folder, "larpsync-server.log");
        Console.Title = "larpSync Server";

        // first run
        if (!File.Exists(configFile))
        {
            ServerSettings fresh = FirstRun();
            File.WriteAllText(configFile, JsonSerializer.Serialize(fresh, new JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine("Config saved! To edit later, modify " + configFile);
            Console.WriteLine();
        }

        ServerSettings? settings;
        try
        {
            settings = JsonSerializer.Deserialize<ServerSettings>(File.ReadAllText(configFile));
        }
        catch (Exception e)
        {
            Console.WriteLine("Couldn't read " + configFile + ": " + e.Message);
            Pause();
            return 1;
        }
        if (settings == null)
        {
            Console.WriteLine(configFile + " is empty.");
            Pause();
            return 1;
        }

        SyncSettings sync = new SyncSettings
        {
            ArmaHost = settings.ArmaHost,
            ArmaPort = settings.ArmaPort,
            ArmaKey = settings.ArmaKey,
            DcsHost = settings.DcsHost,
            DcsPort = settings.DcsPort,
            Name = settings.Name,
            UpdatesPerSecond = settings.UpdatesPerSecond,
            AirMarginKm = settings.AirMarginKm,
            ArmaInfantryToDcs = settings.ArmaInfantryToDcs,
            ArmaCiviliansToDcs = settings.ArmaCiviliansToDcs,
            IndependentCoalition = settings.IndependentCoalition,
        };
        if (settings.DcsSavedGames != "") sync.DcsSavedGames = settings.DcsSavedGames;

        // put DCS-gRPC and the hooks in place
        string savedGames = settings.DcsSavedGames;
        if (savedGames == "")
        {
            savedGames = DcsSetup.FindSavedGames();
        }
        DcsSetup.Run(folder, savedGames, settings.DcsInstall, line => Write(line));
        WriteHookSettings(savedGames, settings);

        Write("larpSync Server started! Arma: " + settings.ArmaHost + ":" + settings.ArmaPort + ", DCS-gRPC: " +
              settings.DcsHost + ":" + settings.DcsPort + ". Use CTRL+C to quit!");

        SyncConnector connector = new SyncConnector(sync);
        connector.Log += line => WriteRaw(line);
        SyncStatus? lastShown = null;
        connector.StatusChanged += status =>
        {
            if (lastShown == null || lastShown.Dcs != status.Dcs || lastShown.Arma != status.Arma)
            {
                Write("DCS " + status.Dcs + ", Arma " + status.Arma);
            }
            lastShown = status;
            Console.Title = "larpSync Server - DCS " + status.Dcs + ", Arma " + status.Arma + " - " +
                            status.UnitsToArma + " units to Arma, " + status.UnitsToDcs + " to DCS";
        };

        // Ctrl+C 
        TaskCompletionSource stop = new TaskCompletionSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            stop.TrySetResult();
        };
        AppDomain.CurrentDomain.ProcessExit += (_, _) => stop.TrySetResult();

        await connector.StartAsync();
        await stop.Task;

        Write("Cya!");
        await connector.StopAsync();
        return 0;
    }

    private static void Write(string line)
    {
        WriteRaw("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + line);
    }

    private static void WriteRaw(string stamped)
    {
        lock (LogLock)
        {
            Console.WriteLine(stamped);
            try
            {
                File.AppendAllText(logFile, stamped + Environment.NewLine);
            }
            catch
            {
                // a locked log file shouldn't stop the sync
            }
        }
    }

    private static ServerSettings FirstRun()
    {
        ServerSettings s = new ServerSettings();
        Console.WriteLine("Hello!");
        Console.WriteLine("larpSync Server first run. Press Enter to keep what's in [brackets].");
        Console.WriteLine();
        s.ArmaHost = Ask("Arma server address", "");
        s.ArmaPort = AskNumber("larpSync port on the Arma server (Addon Options > larpSync > Port)", s.ArmaPort);
        s.ArmaKey = Ask("larpSync key/password (Addon Options > larpSync > Key)", "");
        s.DcsSavedGames = Ask("This DCS server's Saved Games folder", DcsSetup.FindSavedGames());
        s.DcsInstall = Ask("Where DCS is installed", DcsSetup.FindInstall());
        Console.WriteLine();
        return s;
    }

    private static string Ask(string question, string fallback)
    {
        if (Console.IsInputRedirected) return fallback;
        Console.Write(question + (fallback != "" ? " [" + fallback + "]" : "") + ": ");
        string? answer = Console.ReadLine();
        if (answer == null || answer.Trim() == "") return fallback;
        return answer.Trim();
    }

    private static int AskNumber(string question, int fallback)
    {
        while (true)
        {
            string answer = Ask(question, fallback.ToString());
            int number;
            if (int.TryParse(answer, out number) && number > 0 && number < 65536) return number;
            Console.WriteLine("Invalid port number!");
        }
    }

    private static void WriteHookSettings(string savedGames, ServerSettings settings)
    {
        string config = Path.Combine(savedGames, "Config");
        if (!Directory.Exists(config))
        {
            Write("No DCS folder found at " + savedGames + ". Set DcsSavedGames in larpsync-server.json.");
            return;
        }
        string file = Path.Combine(config, "larpSync-server.lua");
        string lua = "-- written by larpSync Server, read by the larpSync-AutoConnect hook\n" +
                     "return { host = " + LuaString(settings.ArmaHost) + ", port = " + settings.ArmaPort +
                     ", key = " + LuaString(settings.ArmaKey) + " }\n";
        try
        {
            File.WriteAllText(file, lua);
        }
        catch (Exception e)
        {
            Write("Couldn't write " + file + ": " + e.Message);
        }
    }

    private static string LuaString(string s)
    {
        return "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    }

    private static void Pause()
    {
        if (Console.IsInputRedirected) return;
        Console.WriteLine("Press any key to close.");
        Console.ReadKey(true);
    }
}

/// <summary>What goes in larpsync-server.json.</summary>
public sealed class ServerSettings
{
    /// <summary>The Arma server's address, as players would type it into larpSync.</summary>
    public string ArmaHost { get; set; } = "127.0.0.1";
    public int ArmaPort { get; set; } = 2306;
    public string ArmaKey { get; set; } = "";
    /// <summary>DCS-gRPC on this DCS server.</summary>
    public string DcsHost { get; set; } = "127.0.0.1";
    public int DcsPort { get; set; } = 50051;
    /// <summary>Shown in the Arma server's log.</summary>
    public string Name { get; set; } = "DCS server";
    public int UpdatesPerSecond { get; set; } = 30;
    public double AirMarginKm { get; set; } = 60;
    public bool ArmaInfantryToDcs { get; set; } = true;
    public bool ArmaCiviliansToDcs { get; set; } = false;
    /// <summary>DCS coalition for Arma's independent side: 1 red, 2 blue, 0 neutral.</summary>
    public int IndependentCoalition { get; set; } = 1;
    /// <summary>The DCS server's Saved Games\DCS folder (blank: find it).</summary>
    public string DcsSavedGames { get; set; } = "";
    /// <summary>Where DCS is installed (blank: find it).</summary>
    public string DcsInstall { get; set; } = "";
}
