using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using larpSync.Core;

namespace larpSync
{
    public partial class RadioPanel : Window
    {
        private static readonly Brush Green = new SolidColorBrush(Color.FromRgb(0x00, 0xFF, 0x00));
        private static readonly Brush TxGreen = new SolidColorBrush(Color.FromRgb(0x96, 0xFF, 0x6D));

        private AcreConnector? acre;
        private readonly Border[] blocks;
        private readonly TextBlock[] names;
        private readonly TextBox[] freqs;
        private readonly Ellipse[] dots;
        private readonly Slider[] volumes;
        private readonly StackPanel[] ups, downs;
        private AcreStatus? last;
        private bool updating;                    // true while we set the controls ourselves
        private int editing;                      // radio whose frequency is being typed in

        public RadioPanel(AcreConnector? acre)
        {
            updating = true;
            InitializeComponent();
            this.acre = acre;
            blocks = new[] { radio1, radio2, radio3, radio4, radio5, radio6 };
            names = new[] { txtName1, txtName2, txtName3, txtName4, txtName5, txtName6 };
            freqs = new[] { txtFreq1, txtFreq2, txtFreq3, txtFreq4, txtFreq5, txtFreq6 };
            dots = new[] { dot1, dot2, dot3, dot4, dot5, dot6 };
            volumes = new[] { sldVol1, sldVol2, sldVol3, sldVol4, sldVol5, sldVol6 };
            ups = new[] { up1, up2, up3, up4, up5, up6 };
            downs = new[] { down1, down2, down3, down4, down5, down6 };
            updating = false;

            if (acre == null) { ShowDisconnected(); }
            else { acre.StatusChanged += OnStatus; Show(acre.Status ); }

            Closed += PanelClosed;
        }

        // connected while the panel is open: start showing the radios
        public void Attach(AcreConnector a)
        {
            acre = a;
            acre.StatusChanged += OnStatus;
            Show(acre.Status);
        }

        // disconnected while the panel is open: back to DISCONNECTED
        public void Detach()
        {
            if (acre != null)
            {
                acre.StatusChanged -= OnStatus;
            }
            acre = null;
            last = null;
            ShowDisconnected();
        }

        private void PanelClosed(object? sender, EventArgs e)
        {
            if (acre != null) acre.StatusChanged -= OnStatus;
        }

        private void OnStatus(AcreStatus s) => Dispatcher.Invoke(() => Show(s));

        private void Show(AcreStatus s)
        {
            last = s;
            updating = true;
            txtTitle.Text = s.Aircraft != "" ? $"{s.PilotName} - {s.Aircraft}" : s.PilotName != "" ? s.PilotName : "larpSync";

            for (int i = 0; i < 6; i++)
            {
                var r = s.Radios[i];

                // in an aircraft, only show the radios it has
                blocks[i].Visibility = s.Cockpit && r.Name == "" ? Visibility.Collapsed : Visibility.Visible;
                names[i].Text = r.Name != "" ? $"{i + 1}: {r.Name}" : $"Radio {i + 1}";

                // the cockpit tunes the radios while you're in one
                ups[i].IsEnabled = downs[i].IsEnabled = !s.Cockpit;
                freqs[i].IsReadOnly = s.Cockpit;

                if (editing != i + 1)
                {
                    if (!r.Usable) { freqs[i].Text = "Not usable in ACRE"; freqs[i].Foreground = Brushes.Gray; }
                    else if (r.Receiving) { freqs[i].Text = r.Speaker; freqs[i].Foreground = Brushes.White; }
                    else { freqs[i].Text = $"{r.FrequencyMHz:0.000} MHz"; freqs[i].Foreground = Green; }
                }

                // bright green transmitting, green selected, orange ready, red not ready/usable
                if (!r.Ready || !r.Usable) dots[i].Fill = Brushes.Red;
                else if (s.Transmitting == i + 1) dots[i].Fill = TxGreen;
                else if (s.Selected == i + 1) dots[i].Fill = Brushes.Green;
                else dots[i].Fill = Brushes.Orange;

                volumes[i].Value = r.Volume * 100;
            }
            updating = false;
        }

        private void ShowDisconnected()
        {
            updating = true;
            txtTitle.Text = "larpSync";

            for (int i = 0; i < 6; i++)
            {
                blocks[i].Visibility = Visibility.Visible;
                names[i].Text = $"Radio {i + 1}";
                freqs[i].Text = "DISCONNECTED";
                freqs[i].Foreground = Brushes.Red;
                dots[i].Fill = Brushes.Red;
                volumes[i].Value = 0;
            }
            updating = false;
        }

        private void Tune(int radio, double mhz)
        {
            var f = Math.Round(Math.Clamp(mhz, 30, 512), 3);
            if (acre != null)
            {
                acre.SetFrequency(radio, f);
            }
            AppSettings.Current.Radio(radio).MHz = f;
            AppSettings.Current.Save();
        }

        private void Step_Click(object sender, RoutedEventArgs e)
        {
            var parts = ((string)((Button)sender).Tag).Split(':');   // "radio:step", e.g. "2:-0.1"
            int radio = int.Parse(parts[0]);
            double step = double.Parse(parts[1], CultureInfo.InvariantCulture);
            if (last != null) Tune(radio, last.Radios[radio - 1].FrequencyMHz + step);
        }

        private void Freq_GotFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            var box = (TextBox)sender;
            if (box.IsReadOnly || last == null) return;
            editing = int.Parse((string)box.Tag);
            box.Text = last.Radios[editing - 1].FrequencyMHz.ToString("0.000", CultureInfo.InvariantCulture);
            box.SelectAll();
        }

        private void Freq_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter && e.Key != Key.Escape) return;
            if (e.Key == Key.Escape) editing = 0;
            Keyboard.ClearFocus();
        }

        private void Freq_LostFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            var box = (TextBox)sender;
            int radio = editing;
            editing = 0;
            if (radio != 0 && double.TryParse(box.Text.Replace(',', '.').Replace("MHz", "").Trim(),
                    NumberStyles.Float, CultureInfo.InvariantCulture, out var mhz))
                Tune(radio, mhz);
            if (last != null) Show(last);
        }

        private void Volume_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (updating) return;
            int radio = int.Parse((string)((Slider)sender).Tag);
            if  (acre != null) acre.SetVolume(radio, e.NewValue / 100);
            AppSettings.Current.Radio(radio).Volume = e.NewValue / 100;
            AppSettings.Current.Save();
        }

        private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => DragMove();

        private void Close_Click(object sender, RoutedEventArgs e) => Close();
    }
}
