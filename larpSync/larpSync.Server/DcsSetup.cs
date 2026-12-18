using Microsoft.Win32;

namespace larpSync.Server;

// sets up grpc and the hooks on a dcs server, runs every time because dcs updates undo it
public static class DcsSetup
{
    private const string GrpcLine = "dofile(lfs.writedir()..[[Scripts\\DCS-gRPC\\grpc-mission.lua]])";

    // find the saved games folder (dedicated server first)
    public static string FindSavedGames()
    {
        string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Saved Games");
        string[] names = new string[] { "DCS.dcs_serverrelease", "DCS.server", "DCS.openbeta_server", "DCS", "DCS.openbeta" };
        foreach (string name in names)
        {
            string path = Path.Combine(root, name);
            if (Directory.Exists(path)) return path;
        }
        return Path.Combine(root, "DCS");
    }

    // find where dcs is installed (registry first, then steam)
    public static string FindInstall()
    {
        if (!OperatingSystem.IsWindows()) return "";
        string[] keys = new string[]
        {
            @"Software\Eagle Dynamics\DCS World Server", @"Software\Eagle Dynamics\DCS World OpenBeta Server",
            @"Software\Eagle Dynamics\DCS World", @"Software\Eagle Dynamics\DCS World OpenBeta",
        };
        foreach (string key in keys)
        {
            using (RegistryKey? k = Registry.CurrentUser.OpenSubKey(key))
            {
                if (k == null) continue;
                string? path = k.GetValue("Path") as string;
                if (path != null && Directory.Exists(path)) return path;
            }
        }
        using (RegistryKey? steam = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
        {
            if (steam != null)
            {
                string? steamPath = steam.GetValue("SteamPath") as string;
                if (steamPath != null)
                {
                    string path = Path.Combine(steamPath, "steamapps", "common", "DCSWorld");
                    if (Directory.Exists(path)) return path;
                }
            }
        }
        return "";
    }

    public static void Run(string appFolder, string savedGames, string install, Action<string> log)
    {
        if (!Directory.Exists(savedGames))
        {
            log("No DCS Saved Games folder at " + savedGames + ". Set DcsSavedGames in larpsync-server.json.");
            return;
        }

        // copy grpc and the hooks over
        string bundle = Path.Combine(appFolder, "DCS Saved Games");
        if (Directory.Exists(bundle))
        {
            int copied = CopyNewer(bundle, savedGames, log);
            if (copied > 0) log("Put " + copied + " DCS-gRPC/larpSync files into " + savedGames);
        }

        // turn on grpc and eval
        string grpcConfig = Path.Combine(savedGames, "Config", "dcs-grpc.lua");
        AddLine(grpcConfig, "autostart = true", log);
        AddLine(grpcConfig, "evalEnabled = true", log);

        // add the line that starts grpc
        if (install == "") install = FindInstall();
        string mission = Path.Combine(install, "Scripts", "MissionScripting.lua");
        if (install == "" || !File.Exists(mission))
        {
            log("Couldn't find DCS's Scripts\\MissionScripting.lua. Set DcsInstall in larpsync-server.json, or add this line to it");
            log("right under dofile('Scripts/ScriptingSystem.lua'):  " + GrpcLine);
            return;
        }
        string text = File.ReadAllText(mission);
        if (text.Contains("grpc-mission.lua")) return;
        string anchor = "dofile('Scripts/ScriptingSystem.lua')";
        int at = text.IndexOf(anchor);
        if (at >= 0) text = text.Insert(at + anchor.Length, "\r\n" + GrpcLine);
        else text = GrpcLine + "\r\n" + text;
        try
        {
            File.WriteAllText(mission, text);
            log("Added the DCS-gRPC line to " + mission + ". Restart the DCS server so it loads.");
        }
        catch (Exception e)
        {
            log("Windows wouldn't let larpSync change " + mission + " (" + e.Message + ").");
            log("Run larpSync Server as administrator once, or add this line right under dofile('Scripts/ScriptingSystem.lua'):  " + GrpcLine);
        }
    }

    // only copy whats missing or changed, and skip it if dcs has it open
    private static int CopyNewer(string from, string to, Action<string> log)
    {
        int copied = 0;
        foreach (string file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(to, Path.GetRelativePath(from, file));
            FileInfo source = new FileInfo(file);
            FileInfo existing = new FileInfo(target);
            if (existing.Exists && existing.Length == source.Length && existing.LastWriteTimeUtc >= source.LastWriteTimeUtc) continue;
            try
            {
                string? dir = Path.GetDirectoryName(target);
                if (dir != null) Directory.CreateDirectory(dir);
                File.Copy(file, target, true);
                copied++;
            }
            catch (IOException)
            {
                log("Couldn't update " + target + " (DCS is using it). It'll be done next start with DCS closed.");
            }
        }
        return copied;
    }

    private static void AddLine(string file, string line, Action<string> log)
    {
        string text = File.Exists(file) ? File.ReadAllText(file) : "";
        if (text.Contains(line)) return;
        string? dir = Path.GetDirectoryName(file);
        if (dir != null) Directory.CreateDirectory(dir);
        if (text.Length > 0 && !text.EndsWith("\n")) text = text + "\r\n";
        File.WriteAllText(file, text + line + "\r\n");
        log("Added \"" + line + "\" to " + file);
    }
}
