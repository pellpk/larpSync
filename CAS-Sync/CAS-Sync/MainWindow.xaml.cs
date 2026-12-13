using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;

namespace rSync
{

    // lets make it so lblConnectedAs says "Connected As: [callsign] ([aircrafttype])" or "Not Connected!"
    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();
        }

        private void btnConnect_Click(object sender, RoutedEventArgs e)
        {
            // todo: add connect logic
        }

        private void btnOpenRadio_Click(object sender, RoutedEventArgs e)
        {
        
        }

        private void btnShowLog_Click(object sender, RoutedEventArgs e)
        {

        }
    }
}