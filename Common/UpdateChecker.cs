using System;
using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;

namespace Bitfish
{
    /// <summary>
    /// Checks the GitHub repository for a newer release and reports it.
    /// Uses the public GitHub API (no token needed):
    /// GET https://api.github.com/repos/grimgravy/bitfish-Wotlk/releases/latest
    /// </summary>
    internal static class UpdateChecker
    {
        private const string LatestReleaseUrl =
            "https://api.github.com/repos/grimgravy/bitfish-Wotlk/releases/latest";

        internal class UpdateInfo
        {
            public Version LatestVersion;
            public string Tag;
            public string ReleaseUrl;
            public string DownloadUrl;
        }

        internal static Version CurrentVersion
        {
            get { return Assembly.GetExecutingAssembly().GetName().Version; }
        }

        /// <summary>
        /// Returns update info when a newer release exists, null when
        /// already up to date or when the check fails (offline etc.).
        /// Runs on a background thread; never throws.
        /// </summary>
        internal static async Task<UpdateInfo> CheckAsync()
        {
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                using (var client = new WebClient())
                {
                    client.Headers.Add("User-Agent", "Bitfish-UpdateChecker");
                    client.Headers.Add("Accept", "application/vnd.github+json");
                    string json = await client.DownloadStringTaskAsync(LatestReleaseUrl);

                    using (JsonDocument doc = JsonDocument.Parse(json))
                    {
                        JsonElement root = doc.RootElement;
                        string tag = root.GetProperty("tag_name").GetString();
                        string releaseUrl = root.GetProperty("html_url").GetString();
                        string downloadUrl = releaseUrl;

                        // Prefer the first .zip asset as the download link.
                        if (root.TryGetProperty("assets", out JsonElement assets))
                        {
                            foreach (JsonElement asset in assets.EnumerateArray())
                            {
                                string name = asset.GetProperty("name").GetString();
                                if (name != null && name.EndsWith(".zip",
                                        StringComparison.OrdinalIgnoreCase))
                                {
                                    downloadUrl = asset
                                        .GetProperty("browser_download_url").GetString();
                                    break;
                                }
                            }
                        }

                        Version latest = ParseVersion(tag);
                        if (latest != null && latest > CurrentVersion)
                        {
                            return new UpdateInfo
                            {
                                LatestVersion = latest,
                                Tag = tag,
                                ReleaseUrl = releaseUrl,
                                DownloadUrl = downloadUrl
                            };
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("Update check failed: " + ex.Message);
            }
            return null;
        }

        private static Version ParseVersion(string tag)
        {
            if (string.IsNullOrWhiteSpace(tag))
                return null;
            string cleaned = tag.Trim().TrimStart('v', 'V');
            // Drop any suffix like -beta.
            int dash = cleaned.IndexOf('-');
            if (dash >= 0)
                cleaned = cleaned.Substring(0, dash);
            Version version;
            return Version.TryParse(cleaned, out version) ? version : null;
        }
    }
}
