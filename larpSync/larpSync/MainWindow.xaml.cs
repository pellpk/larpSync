using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;
using System.Windows.Threading;
using System.Windows.Interop;
using larpSync.Core;
using larpSync.Core.Dcs;
using InputManager = larpSync.Core.Input.InputManager;   // WPF has its own InputManager too
using larpSync.Core.Update;
using System.Reflection;

namespace larpSync
{
    public partial class MainWindow : Window
    {
        private SyncConnector? sync;
        private AcreConnector? acre;
        private RadioPanel? radioPanel;
        private string connectedTo = "";
        private readonly DispatcherTimer hookTimer = new() { Interval = TimeSpan.FromSeconds(3) };
        private readonly List<string> log = new();
        private bool logErrorShown = false;
        private System.Windows.Forms.NotifyIcon? trayIcon;   // in the notification area while hidden there
        private bool reallyQuit = false;                     // true when quitting for real
        // settings tab
        private bool loading;
        private InputManager? input;
        private CancellationTokenSource? capture;
        private TextBlock[] bindTexts = Array.Empty<TextBlock>();
        private ComboBox[] earBoxes = Array.Empty<ComboBox>();

        private readonly string logPath = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "larpSync", "logs", $"log_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.txt");

        public MainWindow()
        {
            InitializeComponent();
            Loaded += MainWindow_Loaded;

            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(logPath)!);
            WriteLogToFile($"[{DateTime.Now:HH:mm:ss}] larpSync started");

            lblConnectedAs.Content = "Not Connected!";

            // settings tab
            loading = true;
            var s = AppSettings.Current;
            txtPilotName.Text = s.PilotName;
            chkSyncHere.IsChecked = s.SyncOnThisPc;
            chkMinimize.IsChecked = s.MinimizeToTray;
            bindTexts = new[] { txtBind1, txtBind2, txtBind3, txtBind4, txtBind5, txtBind6 };
            earBoxes = new[] { cmbEar1, cmbEar2, cmbEar3, cmbEar4, cmbEar5, cmbEar6 };
            for (int i = 0; i < 6; i++)
                earBoxes[i].SelectedIndex = s.Radio(i + 1).Ear + 1;   // -1/0/1 -> Left/Both/Right
            txtArmaIP.Text = s.ArmaAddress;
            txtArmaPassword.Text = s.ArmaKey;
            chkAutoConnect.IsChecked = s.AutoConnect;
            loading = false;

            StartInput();

            // auto-connect
            hookTimer.Tick += (_, _) => CheckAutoConnect();
            hookTimer.Start();
            Loaded += async (_, _) =>
            {
                if (s.AutoConnect && s.ArmaAddress != "") await Connect(s.ArmaAddress, s.ArmaKey, s.SyncOnThisPc);
            };
            MakeTrayIcon();
            Closed += async (_, _) =>
            {
                if (trayIcon != null)
                {
                    trayIcon.Visible = false;    
                    trayIcon.Dispose();
                }
                if (radioPanel != null)
                {
                    radioPanel.Close();       
                }
                await Disconnect();
            };
        }

        // the tray icon
        private void MakeTrayIcon()
        {
            System.Windows.Forms.ToolStripMenuItem open = new System.Windows.Forms.ToolStripMenuItem("Open");
            open.Click += (_, _) => ShowFromTray();
            System.Windows.Forms.ToolStripMenuItem quit = new System.Windows.Forms.ToolStripMenuItem("Quit");
            quit.Click += (_, _) =>
            {
                reallyQuit = true;
                Close();
            };
            System.Windows.Forms.ContextMenuStrip menu = new System.Windows.Forms.ContextMenuStrip();
            menu.Items.Add(open);
            menu.Items.Add(quit);

            trayIcon = new System.Windows.Forms.NotifyIcon();
            string? exe = Environment.ProcessPath;
            if (exe != null)
            {
                trayIcon.Icon = System.Drawing.Icon.ExtractAssociatedIcon(exe);
            }
            trayIcon.Text = "larpSync";
            trayIcon.ContextMenuStrip = menu;
            trayIcon.DoubleClick += (_, _) => ShowFromTray();
            trayIcon.Visible = false;
        }

        private void ShowFromTray()
        {
            Show();
            WindowState = WindowState.Normal;
            Activate();
            if (trayIcon != null)
            {
                trayIcon.Visible = false;
            }
        }

        // closing with "minimize to tray" on
        protected override void OnClosing(CancelEventArgs e)
        {
            if (AppSettings.Current.MinimizeToTray && !reallyQuit)
            {
                e.Cancel = true;
                Hide();
                if (trayIcon != null)
                {
                    trayIcon.Visible = true;
                }
                return;
            }
            base.OnClosing(e);
        }

        private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            ReleaseNo? latest = await UpdateChecker.GetLatestReleaseAsync(line => log.Add($"[{DateTime.Now:HH:mm:ss}] {line}"));

            if (latest == null) { return; }

            Version mine = Assembly.GetEntryAssembly()!.GetName().Version;
            if (latest.Version > mine)
            {
                MessageBoxResult answer = MessageBox.Show(
                    "larpSync " + latest.Version + " is available! Would you like to update?\n\nCurrent version: " + mine,
                    "larpSync update",
                    MessageBoxButton.YesNo);
                if (answer == MessageBoxResult.Yes)
                {
                    string updater = System.IO.Path.Combine(AppContext.BaseDirectory, "Update larpSync.exe");
                    if (File.Exists(updater))
                    {
                        Process.Start(new ProcessStartInfo(updater) { UseShellExecute = true });
                        reallyQuit = true;
                        Application.Current.Shutdown();
                    }
                    else
                    {
                        Process.Start(new ProcessStartInfo(latest.DownloadURL) { UseShellExecute = true });
                    }
                }
            }

        }

        private async void btnConnect_Click(object sender, RoutedEventArgs e)
        {
            // check if its already running, if so, disconnect
            if (sync != null || acre != null)
            {
                btnConnect.IsEnabled = false;
                await Disconnect();
                btnConnect.IsEnabled = true;
                return;
            }

            AppSettings.Current.ArmaAddress = txtArmaIP.Text.Trim();
            AppSettings.Current.ArmaKey = txtArmaPassword.Text;
            AppSettings.Current.Save();
            await Connect(txtArmaIP.Text, txtArmaPassword.Text, AppSettings.Current.SyncOnThisPc);
        }

        private async Task Connect(string address, string key, bool syncHere)
        {
            // make it so you can connect to the arma server, also split ips by a colon 
            string[] parts = address.Trim().Split(':');
            string host = parts[0] == "" ? "127.0.0.1" : parts[0];
            int port = 50150;
            if (parts.Length > 1) int.TryParse(parts[1], out port);
            connectedTo = address.Trim();

            if (syncHere)
            {
                sync = new SyncConnector(new SyncSettings
                {
                    ArmaHost = host,
                    ArmaPort = port,
                    ArmaKey = key,
                });
                sync.StatusChanged += s => Dispatcher.BeginInvoke(() => ShowStatus(s));
                sync.Log += line => Dispatcher.BeginInvoke(() => { log.Add(line); WriteLogToFile(line); });
                sync.MissionPatchOffer += (mission, summary) => Dispatcher.BeginInvoke(() => OfferMissionPatch(mission, summary));
                await sync.StartAsync(); // returns straight away, reconnects itself
            }
            else
            {
                SetDot(dotSync, LinkState.Off, "The DCS server does the sync");
                lblU2A3.Content = "DCS Units in Arma: -";
                lblU2DCS.Content = "Arma Units in DCS: -";
            }

            // the radio (ACRE through TeamSpeak)
            var s = AppSettings.Current;
            acre = new AcreConnector(new AcreSettings
            {
                ArmaHost = host,
                ArmaPort = port,
                ArmaKey = key,
                PilotName = s.PilotName,
                FrequenciesMHz = s.Radios.Select(r => r.MHz).ToArray(),
            });
            for (int n = 1; n <= 6; n++)
            {
                acre.SetVolume(n, s.Radio(n).Volume);
                acre.SetEar(n, s.Radio(n).Ear);
            }
            acre.StatusChanged += st => Dispatcher.BeginInvoke(() => ShowRadioStatus(st));
            acre.Log += line => Dispatcher.BeginInvoke(() => { log.Add(line); WriteLogToFile(line); });
            await acre.StartAsync();

            if (radioPanel != null)
            {
                radioPanel.Attach(acre);
            }

            btnConnect.Content = "Disconnect";
        }

        // singleplayer weather fix...
        // DCS is shit and can't change time or clouds mid-mission, so we need to rewrite the .miz
        private void OfferMissionPatch(string mission, string summary)
        {
            if (sync == null) return;
            MessageBoxResult answer = MessageBox.Show(
                "Arma's time and weather (" + summary + ") aren't in your DCS mission.\n\n" +
                "Write them into " + System.IO.Path.GetFileName(mission) + "? You'll need to restart the mission in DCS.\n" +
                "The original is kept as a backup in the same folder.",
                "larpSync", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer == MessageBoxResult.Yes)
            {
                sync.PatchSingleplayerMission(mission);
            }
        }

        private async Task Disconnect()
        {
            if (radioPanel != null)
            {
                radioPanel.Detach();
            }
            if (sync != null) { await sync.StopAsync(); sync = null; }
            if (acre != null) { await acre.StopAsync(); acre = null; }
            connectedTo = "";
            btnConnect.Content = "Connect";
            lblConnectedAs.Content = "Not Connected!";
            foreach (var dot in new[] { dotArma, dotTS, dotDCS, dotSync }) SetDot(dot, LinkState.Off, "");
        }

        // a DCS server with the larpSync-AutoConnect hook tells us which Arma server to use
        private async void CheckAutoConnect()
        {
            if (chkAutoConnect.IsChecked != true) return;
            var hook = HookStatus.Read();
            if (hook is not { IsCurrent: true } || hook.ArmaAddress == "" || hook.ArmaAddress == connectedTo) return;

            if (sync != null || acre != null) await Disconnect();
            txtArmaIP.Text = hook.ArmaAddress;
            txtArmaPassword.Text = hook.ArmaKey;
            log.Add($"[{DateTime.Now:HH:mm:ss}] DCS server says the Arma server is {hook.ArmaAddress}, connecting");
            await Connect(hook.ArmaAddress, hook.ArmaKey, syncHere: false);   // the DCS server runs the sync
        }

        // radio status
        private void ShowRadioStatus(AcreStatus s)
        {
            // a late update from a connection that's already been closed
            if (acre == null) return;
            SetDot(dotTS, s.TeamSpeak, s.TeamSpeak == LinkState.Connected ? "ACRE plugin connected" : s.Detail);
            if (sync == null)
            {
                SetDot(dotArma, s.Arma, s.Detail);
                SetDot(dotDCS, s.Dcs, s.Dcs == LinkState.Connected ? $"Arma sees your {s.Aircraft}" : s.Detail);
            }
            lblConnectedAs.Content = s.PilotName == "" ? "Not Connected!"
                : s.Aircraft == "" ? $"Connected as: {s.PilotName}"
                : $"Connected as: {s.PilotName} ({s.Aircraft})";
        }

        // runs every time something changes 
        private void ShowStatus(SyncStatus s)
        {
            if (sync == null) return;
            SetDot(dotDCS, s.Dcs, s.DcsDetail);
            SetDot(dotArma, s.Arma, s.ArmaDetail);

            if (s.Dcs == LinkState.Connected && s.Arma == LinkState.Connected)
                SetDot(dotSync, LinkState.Connected, "Syncing");
            else if (s.Dcs == LinkState.Error || s.Arma == LinkState.Error)
                SetDot(dotSync, LinkState.Error, "Not syncing");
            else
                SetDot(dotSync, LinkState.Off, "");

            lblU2A3.Content = $"DCS Units in Arma: {s.UnitsToArma}";
            lblU2DCS.Content = $"Arma Units in DCS: {s.UnitsToDcs}";
        }

        // set the dot colour based off of the status
        private static void SetDot(Ellipse dot, LinkState state, string detail)
        {
            dot.Fill = state switch
            {
                LinkState.Connected => Brushes.Green,
                LinkState.Connecting => Brushes.Orange,
                LinkState.Error => Brushes.Red,
                _ => Brushes.Gray,
            };
            dot.ToolTip = detail;
        }

        private void WriteLogToFile(string line)
        {
            try
            {
                File.AppendAllText(logPath, line + "\n", Encoding.UTF8);
            }
            catch (Exception ex)
            {
                if (!logErrorShown)
                {
                    logErrorShown = true;
                    MessageBox.Show($"Failed to write log to file: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void btnOpenRadio_Click(object sender, RoutedEventArgs e)
        {
            if (radioPanel != null) { radioPanel.Activate(); return; }
            radioPanel = new RadioPanel(acre);
            radioPanel.Closed += (_, _) => radioPanel = null;
            radioPanel.Show();
        }

        private void chkAutoConnect_Changed(object sender, RoutedEventArgs e)
        {
            if (loading) return;
            AppSettings.Current.AutoConnect = chkAutoConnect.IsChecked == true;
            AppSettings.Current.Save();
        }

        private void chkMinimize_Changed(object sender, RoutedEventArgs e)
        {
            if (loading) return;
            AppSettings.Current.MinimizeToTray = chkMinimize.IsChecked == true;
            AppSettings.Current.Save();
        }

        private void btnShowLog_Click(object sender, RoutedEventArgs e)
        {
            Process.Start("notepad.exe", logPath);
        }

        private void txtPilotName_LostFocus(object sender, RoutedEventArgs e)
        {
            AppSettings.Current.PilotName = txtPilotName.Text.Trim();
            AppSettings.Current.Save();
            // already connected: use the new name now instead of on the next connect
            if (acre != null)
            {
                acre.SetPilotName(AppSettings.Current.PilotName);
            }
        }

        private void chkSyncHere_Changed(object sender, RoutedEventArgs e)
        {
            if (loading) return;
            AppSettings.Current.SyncOnThisPc = chkSyncHere.IsChecked == true;
            AppSettings.Current.Save();
        }

        private void cmbEar_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (loading) return;
            for (int i = 0; i < 6; i++)
            {
                AppSettings.Current.Radio(i + 1).Ear = earBoxes[i].SelectedIndex - 1;
                acre?.SetEar(i + 1, earBoxes[i].SelectedIndex - 1);
            }
            AppSettings.Current.Save();
        }

        // a radio's push-to-talk 
        private void Ptt(int radio, bool down)
        {
            if (acre == null) return;
            if (down) acre.StartTransmit(radio);
            else if (acre.Status.Transmitting == radio) acre.StopTransmit();
        }

        // keyboard + HOTAS push-to-talk 
        private void StartInput()
        {
            if (input != null) return;
            input = new InputManager(new WindowInteropHelper(this).EnsureHandle());
            input.BindChanged += (radio, down) => Dispatcher.Invoke(() => Ptt(radio, down));
            Closed += (_, _) => input.Dispose();

            for (int n = 1; n <= 6; n++) input.SetBind(n, AppSettings.Current.Radio(n).Ptt);
            ShowBinds();
        }

        private void ShowBinds()
        {
            for (int i = 0; i < 6; i++)
            {
                bindTexts[i].Text = AppSettings.Current.Radio(i + 1).Ptt?.ToString() ?? "Not bound";
                bindTexts[i].ToolTip = bindTexts[i].Text; // full name when it's cut off
            }
        }

        private async void btnSet_Click(object sender, RoutedEventArgs e)
        {
            if (input == null) return;
            if (capture != null) { capture.Cancel(); return; } // clicking Set again cancels

            var button = (Button)sender;
            int radio = int.Parse((string)button.Tag);
            capture = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            button.Content = "...";

            var bind = await input.CaptureAsync(capture.Token);

            capture = null;
            button.Content = "Set";
            if (bind == null) return; // cancelled or timed out

            AppSettings.Current.Radio(radio).Ptt = bind;
            AppSettings.Current.Save();
            input.SetBind(radio, bind);
            ShowBinds();
        }

        private void btnClear_Click(object sender, RoutedEventArgs e)
        {
            int radio = int.Parse((string)((Button)sender).Tag);
            AppSettings.Current.Radio(radio).Ptt = null;
            AppSettings.Current.Save();
            input?.SetBind(radio, null);
            ShowBinds();
        }

        private void btnRescan_Click(object sender, RoutedEventArgs e) => input?.FindDevices();
    }
}