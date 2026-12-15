using System.Configuration;
using System.Data;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace rSync
{
    public partial class App : Application
    {
        private Mutex? singleInstance;

        protected override void OnStartup(StartupEventArgs e)
        {
            bool createdNew;
            singleInstance = new Mutex(true, "rSync-single-instance", out createdNew);

            if (createdNew == false)
            {
                MessageBox.Show("rSync is already running!", "rSync", MessageBoxButton.OK, MessageBoxImage.Information);
                StartupUri = null!;          
                Shutdown();
                return;
            }

            // %LOCALAPPDATA%\rSync\logs\crash_<time>.txt
            DispatcherUnhandledException += OnUiCrash;
            AppDomain.CurrentDomain.UnhandledException += OnBackgroundCrash;
            TaskScheduler.UnobservedTaskException += OnTaskCrash;

            base.OnStartup(e);
        }

        // if ui breaks fucking IGNORE IT but tell the user B) 
        private void OnUiCrash(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
        {
            string file = WriteCrash("UI thread", e.Exception);
            MessageBox.Show("rSync hit an error and kept running:\n\n" + e.Exception.Message + "\n\nDetails were saved to:\n" + file,
                "rSync", MessageBoxButton.OK, MessageBoxImage.Error);
            e.Handled = true;
        }

        // log bg crash
        private void OnBackgroundCrash(object sender, UnhandledExceptionEventArgs e)
        {
            Exception? ex = e.ExceptionObject as Exception;
            if (ex == null)
            {
                ex = new Exception("Unknown error: " + e.ExceptionObject);
            }
            WriteCrash("background thread", ex);
        }

        // log task crashes
        private void OnTaskCrash(object? sender, UnobservedTaskExceptionEventArgs e)
        {
            WriteCrash("background task", e.Exception);
            e.SetObserved();
        }

        private static string WriteCrash(string where, Exception ex)
        {
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "rSync", "logs");
            string file = Path.Combine(folder, "crash_" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss") + ".txt");
            try
            {
                Directory.CreateDirectory(folder);
                string version = "?";
                System.Reflection.Assembly? entry = System.Reflection.Assembly.GetEntryAssembly();
                if (entry != null)
                {
                    Version? v = entry.GetName().Version;
                    if (v != null)
                    {
                        version = v.ToString();
                    }
                }
                string text = "rSync " + version + " crashed on the " + where + " at " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\n\n" + ex.ToString() + "\n";
                File.AppendAllText(file, text);
            }
            catch
            {
            }
            return file;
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
