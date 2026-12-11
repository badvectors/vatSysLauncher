using Newtonsoft.Json;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using vatSysLauncher.Models;

namespace vatSysLauncher.Controllers
{
    public class Plugins
    {
        public static async Task Init()
        {
            Launcher.PluginsAvailable.Clear();

            Launcher.PluginsInstalled.Clear();

            Launcher.MainViewModel.PluginsLoading = Visibility.Visible;

            var available = await GetAvailable();

            Launcher.PluginsAvailable = available;

            var plugins = new List<string>();

            foreach (var plugin in available.Where(x => x.Remove == false))
            {
                plugins.Add(plugin.Name);
            }

            Launcher.MainViewModel.PluginsAvailable = plugins;

            Launcher.MainViewModel.PluginsLoading = Visibility.Hidden;

            var pluginOptions = new List<PluginInstalled>();

            var installed = GetInstalled();

            Launcher.PluginsInstalled = installed;

            Launcher.MainViewModel.PluginsList = installed;
        }

        private static async Task<List<PluginResponse>> GetAvailable()
        {
            var plugins = new List<PluginResponse>();

            List<PluginResponse> pluginResponses;

            const string warningKey = "Plugins";

            try
            {
                using var response = await Launcher.HttpClient.GetAsync(Launcher.PluginsUrl);

                if (!response.IsSuccessStatusCode)
                {
                    Launcher.SetWarning(warningKey, $"Couldn't check for plugin updates (server returned {(int)response.StatusCode}).");
                    return plugins;
                }

                var content = await response.Content.ReadAsStringAsync();

                pluginResponses = JsonConvert.DeserializeObject<List<PluginResponse>>(content);
            }
            catch (Exception ex)
            {
                // plugin server unreachable (DNS, offline, timeout) or bad JSON - carry on with no plugins
                Launcher.SetWarning(warningKey, $"Couldn't check for plugin updates ({Launcher.Describe(ex)}).");
                return plugins;
            }

            if (pluginResponses == null)
            {
                Launcher.SetWarning(warningKey, "Couldn't check for plugin updates (server sent an unexpected response).");
                return plugins;
            }

            Launcher.ClearWarning(warningKey);

            foreach (var pluginResponse in pluginResponses)
            {
                if (pluginResponse.Development && !Launcher.Settings.IncludeDevelopment) continue;
                plugins.Add(pluginResponse);
            }

            return plugins;
        }

        private static List<PluginInstalled> GetInstalled()
        {
            var plugins = new List<PluginInstalled>();

            if (Launcher.Settings == null ||
                string.IsNullOrWhiteSpace(Launcher.Settings.BaseDirectory) ||
                string.IsNullOrWhiteSpace(Launcher.Settings.ProfileDirectory)) 
                return plugins;

            var profileDirectories = Directory.Exists(Launcher.Settings.ProfileDirectory)
                ? Directory.GetDirectories(Launcher.Settings.ProfileDirectory)
                : [];

            foreach (var directory in profileDirectories)
            {
                if (directory == Launcher.WorkingDirectory) continue;

                var profile = directory.Split('\\').Last();

                var subdirectories = Directory.GetDirectories(directory);

                var pluginDirectory = subdirectories.FirstOrDefault(x => x.EndsWith("Plugins"));

                if (pluginDirectory == null) continue;

                foreach (var dir in Directory.GetDirectories(pluginDirectory))
                {
                    var files = Directory.GetFiles(dir);

                    foreach (var file in files)
                    {
                        var split = file.Split('\\');

                        var pluginAvailable = Launcher.PluginsAvailable.FirstOrDefault(x => x.DllName == split.Last());

                        if (pluginAvailable == null) continue;

                        var localVersion = new Version();

                        try
                        {
                            localVersion = GetLocalVersion(file);
                        }
                        catch { }

                        plugins.Add(new PluginInstalled(pluginAvailable.Name, profile, dir, pluginAvailable.Version, localVersion, pluginAvailable.Remove));

                        break;
                    }
                }
            }

            if (!Directory.Exists(Launcher.PluginsBaseDirectory)) return plugins;

            foreach (var dir in Directory.GetDirectories(Launcher.PluginsBaseDirectory))
            {
                var files = Directory.GetFiles(dir);

                foreach (var file in files)
                {
                    var split = file.Split('\\');

                    var pluginAvailable = Launcher.PluginsAvailable.FirstOrDefault(x => x.DllName == split.Last());

                    if (pluginAvailable == null) continue;

                    var localVersion = new Version();

                    try
                    {
                        localVersion = GetLocalVersion(file);
                    }
                    catch { }

                    var remove = pluginAvailable.Remove || pluginAvailable.PreventBaseInstall;

                    plugins.Add(new PluginInstalled(pluginAvailable.Name, Launcher.PluginsBaseDirectoryName, dir, pluginAvailable.Version, localVersion, remove));

                    break;
                }
            }

            return plugins;
        }

        /// <summary>
        /// True if the plugin's DLL is anywhere in the profile's Plugins folder, whatever folder it sits in
        /// (profiles often ship plugins under their own folder names, e.g. "ATIS Plugin").
        /// </summary>
        public static bool IsInProfile(PluginResponse plugin, string profile)
        {
            if (string.IsNullOrWhiteSpace(plugin?.DllName) || string.IsNullOrWhiteSpace(Launcher.Settings?.ProfileDirectory)) return false;

            var pluginsDirectory = Path.Combine(Launcher.Settings.ProfileDirectory, profile, "Plugins");

            if (!Directory.Exists(pluginsDirectory)) return false;

            try
            {
                return Directory.EnumerateFiles(pluginsDirectory, plugin.DllName, SearchOption.AllDirectories).Any();
            }
            catch
            {
                return false;
            }
        }

        private static Version GetLocalVersion(string file)
        {
            var versionInfo = FileVersionInfo.GetVersionInfo(file);

            var fileVersion = new Version(versionInfo.FileVersion);

            var productVersion = ParseProductVersion(versionInfo.ProductVersion);

            if (productVersion != null && productVersion > fileVersion)
                return productVersion;

            return fileVersion;
        }

        // Parses semver-style product versions (e.g. "1.0.0-beta.3+sha") into a
        // System.Version by using the trailing pre-release number as the revision,
        // so "1.0.0-beta.3+sha" becomes 1.0.0.3.
        private static Version ParseProductVersion(string productVersion)
        {
            if (string.IsNullOrWhiteSpace(productVersion)) return null;

            var withoutMetadata = productVersion.Split('+')[0];

            var parts = withoutMetadata.Split(['-'], 2);

            if (!Version.TryParse(parts[0], out var version)) return null;

            if (parts.Length > 1)
            {
                var match = Regex.Match(parts[1], @"\d+(?!.*\d)");

                if (match.Success && int.TryParse(match.Value, out var revision))
                    return new Version(version.Major, version.Minor, Math.Max(version.Build, 0), revision);
            }

            return version;
        }
    }
}