using System;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using XOutput.Logging;
using XOutput.Tools;
using XOutput.UI.Windows;

namespace XOutput
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application
    {
        private static readonly ILogger logger = LoggerFactory.GetLogger(typeof(App));

        private MainWindowViewModel mainWindowViewModel;
        private SingleInstanceProvider singleInstanceProvider;
        private ArgumentParser argumentParser;

        public App()
        {
            DependencyEmbedder dependencyEmbedder = new DependencyEmbedder();
            dependencyEmbedder.AddPackage("Newtonsoft.Json");
            dependencyEmbedder.AddPackage("SharpDX.DirectInput");
            dependencyEmbedder.AddPackage("SharpDX");
            dependencyEmbedder.AddPackage("Hardcodet.Wpf.TaskbarNotification");
            dependencyEmbedder.AddPackage("Nefarius.ViGEm.Client");
            dependencyEmbedder.Initialize();
            string exePath = Assembly.GetExecutingAssembly().Location;
            string cwd = Path.GetDirectoryName(exePath);
            Directory.SetCurrentDirectory(cwd);

            ApplicationContext globalContext = ApplicationContext.Global;
            globalContext.Resolvers.Add(Resolver.CreateSingleton(Dispatcher));
            globalContext.AddFromConfiguration(typeof(ApplicationConfiguration));
            globalContext.AddFromConfiguration(typeof(UI.UIConfiguration));

            singleInstanceProvider = new SingleInstanceProvider();
            argumentParser = globalContext.Resolve<ArgumentParser>();
#if !DEBUG
            Dispatcher.UnhandledException += async (object sender, DispatcherUnhandledExceptionEventArgs e) => await UnhandledException(e.Exception);
#endif
            AppDomain.CurrentDomain.UnhandledException += (sender, e) => { if (e.ExceptionObject is Exception ex) WriteCrashReport(ex); };
        }

        public async Task UnhandledException(Exception exceptionObject)
        {
            await logger.Error(exceptionObject);
            string report = WriteCrashReport(exceptionObject);
            try { Clipboard.SetText(report); } catch { }
            MessageBox.Show("XOutput+ a rencontré une erreur." + Environment.NewLine
                + "Le rapport est enregistré dans crash.txt (à côté de l'exe) et copié dans le presse-papiers : tu peux l'envoyer tel quel." + Environment.NewLine + Environment.NewLine
                + exceptionObject.Message, "XOutput+");
        }

        /// <summary>
        /// XOutput+: writes a crash report that can be copied and sent.
        /// </summary>
        public static string WriteCrashReport(Exception exceptionObject)
        {
            string report = "XOutput+ " + UI.Windows.MainWindowViewModel.PlusVersion + " (XOutput " + UpdateChecker.Version.AppVersion + ")" + Environment.NewLine
                + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + Environment.NewLine
                + Environment.OSVersion + Environment.NewLine + Environment.NewLine
                + exceptionObject;
            try
            {
                File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "crash.txt"), report + Environment.NewLine + "----" + Environment.NewLine);
            }
            catch { }
            return report;
        }

        private void Application_Startup(object sender, StartupEventArgs e)
        {
            if (singleInstanceProvider.TryGetLock())
            {
                singleInstanceProvider.StartNamedPipe();
                try {
                    var mainWindow = ApplicationContext.Global.Resolve<MainWindow>();
                    mainWindowViewModel = mainWindow.ViewModel;
                    MainWindow = mainWindow;
                    singleInstanceProvider.ShowEvent += mainWindow.ForceShow;
                    if (!argumentParser.Minimized)
                    {
                        mainWindow.Show();
                    }
                    ApplicationContext.Global.Resolve<Devices.Input.Mouse.MouseHook>().StartHook();
                } catch (Exception ex) {
                    logger.Error(ex);
                    MessageBox.Show(ex.ToString());
                    Application.Current.Shutdown();
                }
            }
            else
            {
                singleInstanceProvider.Notify();
                Application.Current.Shutdown();
            }
        }

        private void Application_Exit(object sender, ExitEventArgs e)
        {
            mainWindowViewModel?.Dispose();
            singleInstanceProvider.StopNamedPipe();
            singleInstanceProvider.Close();
            ApplicationContext.Global.Close();
        }
    }
}
