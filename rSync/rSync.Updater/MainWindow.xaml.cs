using System.Diagnostics;
using System.IO;
using System.Windows;
using rSync.Core.Update;

namespace rSync.Updater
{
    public partial class MainWindow : Window
    {

        private CancellationTokenSource c = new CancellationTokenSource();
        public MainWindow()
        {
            InitializeComponent();
            Loaded += MainWindow_Loaded;
        }

        private void btnCancel_Click(object sender, RoutedEventArgs e)
        {
            c.Cancel();
            Close();
        }

        private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            string appExe = Path.Combine(AppContext.BaseDirectory, "rSync.exe");
            Version mine = new Version(0, 0, 0);
            if (File.Exists(appExe))
            {
                string? fileVersion = FileVersionInfo.GetVersionInfo(appExe).FileVersion;
                if (fileVersion != null)
                {
                    mine = Version.Parse(fileVersion);
                }
            }

            ReleaseNo? latest = await UpdateChecker.GetLatestReleaseAsync();
            if (latest == null)
            {
                txtStatus.Text = "Couldn't check for updates.";
                btnCancel.Content = "Close";
                return;
            }
            if (latest.Version <= mine)
            {
                txtStatus.Text = "rSync is up to date (" + mine.ToString(3) + ")!";
                progress.Value = 100;
                btnCancel.Content = "Close";
                return;
            }

            Process[] running = Process.GetProcessesByName("rSync");
            if (running.Length > 0)
            {
                MessageBoxResult answer = MessageBox.Show("rSync needs to close to update. Close it now?", "Update rSync", MessageBoxButton.YesNo);
                if (answer != MessageBoxResult.Yes)
                {
                    Close();
                    return;
                }
                foreach (Process p in running)
                {
                    p.CloseMainWindow();
                    if (!p.WaitForExit(5000))
                    {
                        p.Kill();
                    }
                }
            }

            string file = Path.Combine(Path.GetTempPath(), "rSync Installer v" + latest.Version + ".exe");
            txtStatus.Text = "Downloading rSync " + latest.Version + "...";
            try
            {
                await UpdateChecker.DownloadAsync(latest, file, percent => progress.Value = percent, c.Token);
            }
            catch (Exception ex)
            {
                if (c.IsCancellationRequested)
                {
                    return;
                }
                txtStatus.Text = "Download failed: " + ex.Message;
                btnCancel.Content = "Close";
                return;
            }

            txtStatus.Text = "Installing...";
            ProcessStartInfo start = new ProcessStartInfo(file);
            start.Arguments = "/SILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS";
            start.UseShellExecute = true;
            Process.Start(start);
            Close();
        }
    }
}
