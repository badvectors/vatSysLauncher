using Newtonsoft.Json;
using System.IO;
using System.Windows;
using System.Xml.Serialization;
using vatSysLauncher.Models;

namespace vatSysLauncher.Controllers
{
    public class Profiles
    {
        public static async Task Init()
        {
            Launcher.ProfileOptions.Clear();

            Launcher.MainViewModel.ProfilesLoading = Visibility.Visible;

            var profiles = new List<ProfileOption>();

            var installed = GetInstalled();

            profiles.AddRange(installed);

            var available = await GetAvailable();

            foreach (var profile in available)
            {
                var existing = profiles.FirstOrDefault(x => x.Title == profile.Title);
                if (existing != null)
                {
                    existing.Url = profile.Url;
                    existing.CurrentVersion = profile.CurrentVersion;
                    continue;
                }
                profiles.Add(profile);
            }

            Launcher.ProfileOptions = profiles;

            Launcher.MainViewModel.ProfilesLoading = Visibility.Hidden;

            Launcher.MainViewModel.ProfilesList = Launcher.ProfileOptions;

            var locations = new List<string>
            {
                Launcher.PluginsBaseDirectoryName
            };
            foreach (var profile in profiles.Where(x => x.Installed))
            {
                locations.Add(profile.Title);
            }
            Launcher.MainViewModel.PluginsLocations = locations;
        }

        private static async Task<List<ProfileOption>> GetAvailable()
        {
            var profiles = new List<ProfileOption>();

            List<ProfilesResponse> available;

            const string warningKey = "Profiles";

            try
            {
                using var response = await Launcher.HttpClient.GetAsync(Launcher.ProfilesUrl);

                if (!response.IsSuccessStatusCode)
                {
                    Launcher.SetWarning(warningKey, $"Couldn't check for profile updates (server returned {(int)response.StatusCode}).");
                    return profiles;
                }

                var responseString = await response.Content.ReadAsStringAsync();

                available = JsonConvert.DeserializeObject<List<ProfilesResponse>>(responseString);
            }
            catch (Exception ex)
            {
                // profile server unreachable (DNS, offline, timeout) or bad JSON - carry on with installed profiles only
                Launcher.SetWarning(warningKey, $"Couldn't check for profile updates ({Launcher.Describe(ex)}).");
                return profiles;
            }

            if (available == null)
            {
                Launcher.SetWarning(warningKey, "Couldn't check for profile updates (server sent an unexpected response).");
                return profiles;
            }

            // fetch each profile's version in parallel so a slow server costs one timeout, not one per profile
            var results = await Task.WhenAll(available.Select(GetAvailableProfile));

            profiles.AddRange(results);

            var failed = results.Count(x => x.CurrentVersion == "ERROR");

            Launcher.SetWarning(warningKey, failed == 0 ? null :
                $"Couldn't check the latest version of {failed} profile{(failed == 1 ? "" : "s")}.");

            return profiles;
        }

        private static async Task<ProfileOption> GetAvailableProfile(ProfilesResponse profile)
        {
            var profileOption = new ProfileOption(profile.name, profile.path);

            var profileFile = $"{profile.path}/Profile.xml";

            try
            {
                using var profileResponse = await Launcher.HttpClient.GetAsync(profileFile);

                var contents = await profileResponse.Content.ReadAsStringAsync();

                profileOption.CurrentVersion = GetVersion(contents);
            }
            catch
            {
                profileOption.CurrentVersion = "ERROR";
            }

            return profileOption;
        }

        private static List<ProfileOption> GetInstalled()
        {
            var profiles = new List<ProfileOption>();

            if (Launcher.Settings == null || string.IsNullOrWhiteSpace(Launcher.Settings.ProfileDirectory)) return profiles;

            if (!Directory.Exists(Launcher.Settings.ProfileDirectory)) return profiles;

            foreach (var directory in Directory.GetDirectories(Launcher.Settings.ProfileDirectory))
            {
                if (directory == Launcher.WorkingDirectory) continue;

                var profileOption = new ProfileOption(directory.Split('\\').Last(), null, true);

                var profileFile = Path.Combine(directory, "Profile.xml");

                if (File.Exists(profileFile))
                {
                    var contents = File.ReadAllText(profileFile);

                    profileOption.LocalVersion = GetVersion(contents);
                }

                profiles.Add(profileOption);
            }

            return profiles;
        }

        private static string GetVersion(string contents)
        {
            try
            {
                var serializer = new XmlSerializer(typeof(Profile));

                using var reader = new StringReader(contents);

                var profileXml = (Profile)serializer.Deserialize(reader);

                if (!string.IsNullOrWhiteSpace(profileXml.Version.Revision))
                {
                    return $"{profileXml.Version.AIRAC}.{profileXml.Version.Revision}";
                }

                return $"{profileXml.Version.AIRAC}";
            }
            catch
            {
                return "ERROR";
            }
        }
    }
}
