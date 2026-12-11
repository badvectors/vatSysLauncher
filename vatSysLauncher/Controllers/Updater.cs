using System.Diagnostics;
using System.IO;
using System.Windows;
using vatSysLauncher.Models;

namespace vatSysLauncher.Controllers
{
    public class Updater
    {
        private static List<string> CurrentCommands = [];

        public const string RunningStatus = "Processing updates, please wait ...";
        public const string FailedStatus = "Update failed. See the log below for details.";

        public static List<string> GetCurrentCommands() => CurrentCommands;

        /// <summary>
        /// Function will update all profiles and plugins with an available update.
        /// </summary>
        /// <returns></returns>
        public static async Task<bool> UpdateAll()
        {
            Start();

            CurrentCommands = [.. Launcher.Changes];

            return await Go();
        }

        public static async Task<bool> Run(string command)
        {
            Start();

            CurrentCommands = [command];

            return await Go();
        }

        public static async Task<bool> Run(string[] commands)
        {
            Start();

            CurrentCommands = [.. commands];

            return await Go();
        }

        private static void Start()
        {
            Launcher.SetCanvas("Updater");
            Launcher.MainViewModel.UpdaterStatus = RunningStatus;
            ClearLog();
        }

        private static async Task<bool> Go()
        {
            var commands = CurrentCommands.ToList();

            var success = true;

            try
            {
                foreach (var command in commands)
                {
                    if (!await Go(command))
                    {
                        success = false;
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                SetLog($"Error: {ex.Message}");
                success = false;
            }

            // always recheck for updates afterwards, whether or not every command succeeded
            await Refresh(commands, success);

            return success;
        }

        private static async Task Refresh(List<string> commands, bool success)
        {
            CurrentCommands.Clear();

            try
            {
                await Profiles.Init();

                await Plugins.Init();
            }
            catch { }

            Launcher.GetChanges();

            if (!success)
            {
                // stay on the updater screen so the user can see what went wrong
                Launcher.MainViewModel.UpdaterStatus = FailedStatus;
                return;
            }

            var type = commands.Select(x => x.Split('|')).LastOrDefault(x => x.Length > 1)?[1];

            Launcher.SetCanvas(type == "Plugin" ? "Plugins" : "Profiles");
        }

        private static async Task<bool> Go(string command)
        {
            var split = command.Split('|');

            var success = false;

            if (split[0] == "Delete")
            {
                if (split[1] == "Profile")
                {
                    // delete directory

                    var directory = Path.Combine(Launcher.Settings.ProfileDirectory, split[2]);

                    success = RunDelete(directory);

                    if (!success) return false;
                }
                else if (split[1] == "Plugin")
                {
                    // delete directory

                    success = RunDelete(split[3]);

                    if (!success) return false;

                    SavedPlugins.Removed(split[2], split[3]);
                }
            }
            else if (split[0] == "Install")
            {
                if (split[1] == "Profile")
                {
                    var profileOption = Launcher.ProfileOptions.FirstOrDefault(x => x.Title == split[2]);

                    if (profileOption == null) return Fail($"Profile '{split[2]}' is not available from the profile server.");

                    var directory = Path.Combine(Launcher.Settings.ProfileDirectory, split[2]);

                    if (Path.Exists(directory)) return Fail($"Profile '{split[2]}' is already installed at {directory}.");

                    success = await RunProfileInstall(profileOption);

                    if (!success) return false;

                    success = await RestorePlugins(profileOption.Title);
                }
                else if (split[1] == "Plugin")
                {
                    //Install|Plugin|PluginName|directory
                    //Install|Plugin|badvectors/SimulatorPlugin|C:\Program Files (x86)\vatSys\bin\Plugins

                    var pluginResponse = Launcher.PluginsAvailable.FirstOrDefault(x => x.Name == split[2]);

                    if (pluginResponse == null) return Fail($"Plugin '{split[2]}' is not available from the plugin server.");

                    success = await RunPluginInstall(pluginResponse, split[3]);

                    if (success) SavedPlugins.Added(pluginResponse.Name, split[3]);
                }

            }
            else if (split[0] == "Update")
            {
                if (split[1] == "Profile")
                {
                    var profileOption = Launcher.ProfileOptions.FirstOrDefault(x => x.Title == split[2]);

                    if (profileOption == null) return Fail($"Profile '{split[2]}' is not available from the profile server.");

                    var directory = Path.Combine(Launcher.Settings.ProfileDirectory, split[2]);

                    if (!Path.Exists(directory)) return Fail($"Profile '{split[2]}' is not installed at {directory}.");

                    // download first so a failed download doesn't leave the profile deleted

                    success = await RunDownload(profileOption.DownloadUrl);

                    if (!success) return false;

                    success = RunDelete(directory);

                    if (!success) return false;

                    success = RunExtract(directory);

                    if (!success) return false;

                    success = await RestorePlugins(profileOption.Title);
                }
                else if (split[1] == "Plugin")
                {
                    //Update|Plugin|PluginName|directory

                    var pluginResponse = Launcher.PluginsAvailable.FirstOrDefault(x => x.Name == split[2]);

                    if (pluginResponse == null) return Fail($"Plugin '{split[2]}' is not available from the plugin server.");

                    // download first so a failed download doesn't leave the plugin deleted

                    success = await RunDownload(pluginResponse.DownloadUrl);

                    if (!success) return false;

                    success = RunDelete(split[3]);

                    if (!success) return false;

                    success = RunExtract(split[3]);

                    if (!success) return false;
                }
            }

            CurrentCommands.Remove(command);

            return success;
        }

        /// <summary>
        /// Reinstalls the plugins saved for a profile after it has been installed or upgraded.
        /// Keeps going past a failed plugin so one bad download doesn't stop the rest.
        /// </summary>
        private static async Task<bool> RestorePlugins(string profile)
        {
            var saved = SavedPlugins.Get(profile);

            var success = true;

            foreach (var pluginName in saved)
            {
                var pluginResponse = Launcher.PluginsAvailable.FirstOrDefault(x => x.Name == pluginName);

                if (pluginResponse == null)
                {
                    SetLog($"Error: could not restore plugin '{pluginName}' to {profile} as it is not available from the plugin server.");
                    success = false;
                    continue;
                }

                if (pluginResponse.Remove)
                {
                    SetLog($"Skipped plugin '{pluginName}' for {profile} as it has been withdrawn.");
                    continue;
                }

                if (Plugins.IsInProfile(pluginResponse, profile)) continue;

                var installTo = Path.Combine(Launcher.Settings.ProfileDirectory, profile, "Plugins", pluginResponse.DirectoryName);

                SetLog($"Restoring plugin '{pluginName}' to {profile}.");

                if (!await RunPluginInstall(pluginResponse, installTo))
                {
                    SetLog($"Error: could not restore plugin '{pluginName}' to {profile}.");
                    success = false;
                }
            }

            return success;
        }

        private static bool Fail(string message)
        {
            SetLog($"Error: {message}");
            return false;
        }

        private static bool RunDelete(string directory)
        {
            // delete directory

            var result = Utility.DeleteDirectory(directory);

            //SetLog(result);

            if (!result.Success) return false;

            return true;
        }


        private const string DownloadName = "Temp.zip";

        private static string DownloadPath => Path.Combine(Launcher.WorkingDirectory, DownloadName);

        private static async Task<bool> RunPluginInstall(PluginResponse pluginResponse, string installTo)
        {
            if (!await RunDownload(pluginResponse.DownloadUrl)) return false;

            return RunExtract(installTo);
        }

        private static async Task<bool> RunProfileInstall(ProfileOption profileOption)
        {
            if (!await RunDownload(profileOption.DownloadUrl)) return false;

            return RunExtract(Path.Combine(Launcher.Settings.ProfileDirectory, profileOption.Title));
        }

        private static async Task<bool> RunDownload(string url)
        {
            // create (or empty) working directory

            var workingResult = Utility.CreateDirectory(Launcher.WorkingDirectory);

            if (!workingResult.Success) return false;

            // download file

            var downloadResult = await Utility.DownloadFile(url, DownloadName);

            return downloadResult.Success;
        }

        private static bool RunExtract(string installTo)
        {
            // create directory

            var directoryResult = Utility.CreateDirectory(installTo);

            if (!directoryResult.Success) return false;

            // extract

            var extractResult = Utility.ExtractZip(DownloadPath, installTo);

            if (!extractResult.Success) return false;

            // delete downloaded file

            var deleteResult = Utility.DeleteFile(DownloadPath);

            return deleteResult.Success;
        }

        public static async Task<bool> UpdateSelf(string url)
        {
            Start();

            // download the installer to its own folder, outside the working directory, so the
            // still-running installer never locks files that later installs need to clear

            var updateDirectory = Path.Combine(Launcher.SettingsFolder, "Update");

            var updateResult = Utility.CreateDirectory(updateDirectory);

            if (!updateResult.Success)
            {
                Launcher.MainViewModel.UpdaterStatus = FailedStatus;
                return false;
            }

            // download file

            var downloadResult = await Utility.DownloadFile(url, "Launcher.exe", updateDirectory);

            if (!downloadResult.Success)
            {
                Launcher.MainViewModel.UpdaterStatus = FailedStatus;
                return false;
            }

            // run file
            ProcessStartInfo processStartInfo = new(Path.Combine(updateDirectory, "Launcher.exe"));

            // Start the application as new process
            Process.Start(processStartInfo);

            // Shut down the current (old) process
            Application.Current.Shutdown();

            return true;
        }

        public static void ClearLog()
        {
            Launcher.MainViewModel.UpdaterLog = string.Empty;
        }

        public static void SetLog(string log)
        {
            Launcher.MainViewModel.UpdaterLog += log + Environment.NewLine;
        }
    }
}