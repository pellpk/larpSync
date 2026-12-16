using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.NetworkInformation;
using System.Text;
using System.Threading.Tasks;

namespace larpSync.Core.Update
{
    public sealed record ReleaseNo(Version Version, string DownloadURL, long Size);
    public static class UpdateChecker
    {
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

        static UpdateChecker()
        {
            // set user agent so GitHub doesn't reject our requests
            Http.DefaultRequestHeaders.UserAgent.ParseAdd("larpSync");
        }

        private const string LatestUrl = "https://api.github.com/repos/pellpk/larpSync/releases/latest";

        public static async Task<ReleaseNo?> GetLatestReleaseAsync(Action<string>? log = null)
        {
            try
            {
                string json = await Http.GetStringAsync(LatestUrl);

                using (System.Text.Json.JsonDocument doc = System.Text.Json.JsonDocument.Parse(json))
                {
                    System.Text.Json.JsonElement root = doc.RootElement;

                    // turn the tag "v0.4.0-alpha" into the version 0.4.0
                    string tag = root.GetProperty("tag_name").GetString();
                    tag = tag.TrimStart('v', '.');
                    int dash = tag.IndexOf('-');
                    if (dash >= 0)
                    {
                        tag = tag.Substring(0, dash);
                    }
                    Version version = Version.Parse(tag);

                    // find the installer: the first .exe attached to the release
                    foreach (System.Text.Json.JsonElement asset in root.GetProperty("assets").EnumerateArray())
                    {
                        string name = asset.GetProperty("name").GetString();
                        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                        {
                            string url = asset.GetProperty("browser_download_url").GetString();
                            long size = asset.GetProperty("size").GetInt64();
                            return new ReleaseNo(version, url, size);
                        }
                    }

                    if (log != null)
                    {
                        log("larpSync " + version + " is out but has no installer attached");
                    }
                    return null;
                }
            }
            catch (Exception ex)
            {
                if (log != null)
                {
                    log("Update check failed: " + ex.Message);
                }
                return null;
            }
        }

        public static async Task DownloadAsync(ReleaseNo release, string file, Action<int> progress, CancellationToken cancel)
        {
            using (HttpResponseMessage r = await Http.GetAsync(release.DownloadURL, HttpCompletionOption.ResponseHeadersRead, cancel))
            {
                r.EnsureSuccessStatusCode();

                using (Stream web = await r.Content.ReadAsStreamAsync(cancel))
                {
                    using (FileStream disk = File.Create(file))
                    {
                        byte[] buffer = new byte[81920];
                        long done = 0;
                        while (true)
                        {
                            int read = await web.ReadAsync(buffer, 0, buffer.Length, cancel);
                            if (read == 0)
                            {
                                break;
                            }
                            await disk.WriteAsync(buffer, 0, read, cancel);
                            done += read;
                            progress((int)(done * 100 / release.Size));
                        }
                    }
                }
            }
        }
    }
}
