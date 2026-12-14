using System.Configuration;
using System.Data;
using System.Threading;
using System.Windows;

namespace rSync
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application
    {
        // Windows-wide name: only one rSync at a time can hold it
        private Mutex? singleInstance;

        protected override void OnStartup(StartupEventArgs e)
        {
            bool createdNew;
            singleInstance = new Mutex(true, "rSync-single-instance", out createdNew);

            if (createdNew == false)
            {
                MessageBox.Show("rSync is already running.", "rSync", MessageBoxButton.OK, MessageBoxImage.Information);
                StartupUri = null!;          // no main window this time (the ! tells C# the null is on purpose)
                Shutdown();
                return;
            }

            base.OnStartup(e);
        }

        protected override void OnExit(ExitEventArgs e)
        {
            if (singleInstance != null)
            {
                singleInstance.Dispose();
            }
            base.OnExit(e);
        }
    }

}
