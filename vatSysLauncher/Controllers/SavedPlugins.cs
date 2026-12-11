using Newtonsoft.Json;
using System.IO;

namespace vatSysLauncher.Controllers
{
    /// <summary>
    /// Remembers which plugins the user has installed into each profile (Plugins.json in the settings folder),
    /// so they can be put back after a profile is installed or upgraded.
    /// </summary>
    public class SavedPlugins
    {
        // profile title -> plugin names (e.g. "badvectors/SimulatorPlugin")
        private static Dictionary<string, List<string>> Saved = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Loads the saved plugins file, or creates it from the plugins currently installed if it doesn't exist.
        /// Call after Plugins.Init so the installed list is known.
        /// </summary>
        public static Task Init()
        {
            if (File.Exists(Launcher.PluginsFile))
            {
                try
                {
                    var contents = File.ReadAllText(Launcher.PluginsFile);

                    var loaded = JsonConvert.DeserializeObject<Dictionary<string, List<string>>>(contents);

                    Saved = new(loaded ?? [], StringComparer.OrdinalIgnoreCase);

                    return Task.CompletedTask;
                }
                catch
                {
                    // unreadable file - rebuild it from what's installed
                }
            }

            // installed plugins are only recognised when the plugin server answered; without it we'd save an
            // empty list, so leave the file uncreated and try again next startup
            if (Launcher.PluginsAvailable.Count == 0) return Task.CompletedTask;

            Saved = new(StringComparer.OrdinalIgnoreCase);

            foreach (var plugin in Launcher.PluginsInstalled)
            {
                if (plugin.Profile == Launcher.PluginsBaseDirectoryName) continue;

                AddEntry(plugin.Profile, plugin.Title);
            }

            Save();

            return Task.CompletedTask;
        }

        public static List<string> Get(string profile)
        {
            return Saved.TryGetValue(profile, out var plugins) ? [.. plugins] : [];
        }

        /// <summary>
        /// Records a plugin installed into the given plugin directory (no-op for the base 'All' directory).
        /// </summary>
        public static void Added(string pluginName, string pluginDirectory)
        {
            var profile = GetProfile(pluginDirectory);

            if (profile == null) return;

            AddEntry(profile, pluginName);

            Save();
        }

        /// <summary>
        /// Forgets a plugin deleted from the given plugin directory (no-op for the base 'All' directory).
        /// </summary>
        public static void Removed(string pluginName, string pluginDirectory)
        {
            var profile = GetProfile(pluginDirectory);

            if (profile == null) return;

            if (!Saved.TryGetValue(profile, out var plugins)) return;

            // another copy (e.g. one the profile ships with) is still there, so the profile still has the plugin
            var pluginResponse = Launcher.PluginsAvailable.FirstOrDefault(x => x.Name == pluginName);

            if (pluginResponse != null && Plugins.IsInProfile(pluginResponse, profile)) return;

            plugins.RemoveAll(x => string.Equals(x, pluginName, StringComparison.OrdinalIgnoreCase));

            if (plugins.Count == 0) Saved.Remove(profile);

            Save();
        }

        private static void AddEntry(string profile, string pluginName)
        {
            if (!Saved.TryGetValue(profile, out var plugins))
            {
                plugins = [];
                Saved[profile] = plugins;
            }

            if (!plugins.Contains(pluginName, StringComparer.OrdinalIgnoreCase)) plugins.Add(pluginName);
        }

        // plugin directories look like {ProfileDirectory}\{Profile}\Plugins\{Plugin}
        private static string GetProfile(string pluginDirectory)
        {
            if (string.IsNullOrWhiteSpace(pluginDirectory) || string.IsNullOrWhiteSpace(Launcher.Settings?.ProfileDirectory)) return null;

            try
            {
                var relative = Path.GetRelativePath(Path.GetFullPath(Launcher.Settings.ProfileDirectory), Path.GetFullPath(pluginDirectory));

                if (relative.StartsWith("..") || Path.IsPathRooted(relative)) return null;

                var parts = relative.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);

                if (parts.Length < 2 || !string.Equals(parts[1], "Plugins", StringComparison.OrdinalIgnoreCase)) return null;

                return parts[0];
            }
            catch
            {
                return null;
            }
        }

        private static void Save()
        {
            try
            {
                if (!Directory.Exists(Launcher.SettingsFolder)) Directory.CreateDirectory(Launcher.SettingsFolder);

                File.WriteAllText(Launcher.PluginsFile, JsonConvert.SerializeObject(Saved, Formatting.Indented));
            }
            catch { }
        }
    }
}
