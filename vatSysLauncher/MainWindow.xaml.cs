using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using vatSysLauncher.Controllers;

namespace vatSysManager
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int valueSize);

        private const int DwmwaUseImmersiveDarkMode = 20;
        private const int DwmwaCaptionColor = 35;
        private const int ColorWhite = 0x00FFFFFF;

        public MainWindow()
        {
            InitializeComponent();
            DataContext = Launcher.MainViewModel;
            _ = Init();
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);

            var hwnd = new WindowInteropHelper(this).Handle;
            var useDarkMode = 0;
            DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref useDarkMode, sizeof(int));

            var captionColor = ColorWhite;
            DwmSetWindowAttribute(hwnd, DwmwaCaptionColor, ref captionColor, sizeof(int));
        }

        private async Task Init()
        {
            Settings.Init();

            Launcher.SetCanvas("Home");

            Launcher.SetLoading(true);

            // each step is best-effort: a failure in one must never leave the launcher stuck on "Checking for updates..."
            await TryStep("Launcher version check", Utility.CheckVersion);

            await TryStep("Profile check", Profiles.Init);

            await TryStep("Plugin check", Plugins.Init);

            await TryStep("Saved plugins", SavedPlugins.Init);

            await TryStep("Pending updates", Launcher.CheckForRestart);

            Launcher.SetLoading(false);

            VatSys.Init();

            Launcher.GetChanges();

            try
            {
                Utility.DeleteDirectory(Launcher.WorkingDirectory);
            }
            catch { }
        }

        private static async Task TryStep(string name, Func<Task> step)
        {
            try
            {
                await step();
            }
            catch (Exception ex)
            {
                Launcher.SetWarning($"Startup: {name}", $"{name} failed: {ex.Message}");
            }
        }

        private void SetupButton_Click(object sender, RoutedEventArgs e)
        {
            Launcher.SetCanvas("Setup");
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            Launcher.SetCanvas("Home");
        }

        private void ProfilesButton_Click(object sender, RoutedEventArgs e)
        {
            Launcher.SetCanvas("Profiles");
        }

        private void PluginsButton_Click(object sender, RoutedEventArgs e)
        {
            Launcher.SetCanvas("Plugins");
        }
    }
}