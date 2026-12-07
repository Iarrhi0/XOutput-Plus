using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using XOutput.Devices;
using XOutput.Devices.Input;
using XOutput.Devices.Input.DirectInput;
using XOutput.Devices.Mapper;
using XOutput.Devices.XInput.SCPToolkit;
using XOutput.Devices.XInput.Vigem;
using XOutput.Diagnostics;
using XOutput.Logging;
using XOutput.Tools;
using XOutput.UI.Component;
using XOutput.UpdateChecker;

namespace XOutput.UI.Windows
{
    public class MainWindowViewModel : ViewModelBase<MainWindowModel>, IDisposable
    {
        private readonly int pid = Process.GetCurrentProcess().Id;
        private const string SettingsFilePath = "settings.json";
        private const string GameControllersSettings = "joy.cpl";

        private static readonly ILogger logger = LoggerFactory.GetLogger(typeof(MainWindowViewModel));
        private readonly HidGuardianManager hidGuardianManager;
        private readonly Dispatcher dispatcher;

        private readonly DispatcherTimer timer = new DispatcherTimer();
        private readonly DirectInputDevices directInputDevices = new DirectInputDevices();
        private Action<string> log;
        private Settings settings;
        private bool installed;
        private bool initialized;
        private GameProfileManager profileManager;
        public GameProfileManager ProfileManager => profileManager;

        public MainWindowViewModel(MainWindowModel model, Dispatcher dispatcher, HidGuardianManager hidGuardianManager) : base(model)
        {
            this.dispatcher = dispatcher;
            this.hidGuardianManager = hidGuardianManager;
        }

        public void Dispose()
        {
            foreach (var device in Model.Inputs.Select(x => x.ViewModel.Model.Device))
            {
                device.Dispose();
            }
            foreach (var controller in Model.Controllers.Select(x => x.ViewModel.Model.Controller))
            {
                controller.Dispose();
            }
            timer.Stop();
            profileManager?.Stop();
            directInputDevices.Dispose();
        }

        public void LoadSettings(string settingsFilePath)
        {
            try
            {
                settings = Settings.Load(settingsFilePath);
            }
            catch
            {
                settings = new Settings();
                throw;
            }
        }

        public Settings GetSettings()
        {
            return settings;
        }

        public void Initialize(Action<string> log)
        {
            this.log = log;
            LanguageManager languageManager = LanguageManager.Instance;
            try
            {
                LoadSettings(SettingsFilePath);
                languageManager.Language = settings.Language;
                logger.Info("Loading settings was successful.");
                log(string.Format(Translate("LoadSettingsSuccess"), SettingsFilePath));
            }
            catch (Exception ex)
            {
                logger.Warning("Loading settings was unsuccessful.");
                string error = string.Format(Translate("LoadSettingsError"), SettingsFilePath) + Environment.NewLine + ex.Message;
                log(error);
                MessageBox.Show(error, Translate("Warning"));
            }
            if (settings.HidGuardianEnabled)
            {
                try
                {
                    hidGuardianManager.ResetPid(pid);
                    Model.IsAdmin = true;
                    logger.Info("HidGuardian registry is set");
                    log(string.Format(Translate("HidGuardianEnabledSuccessfully"), pid.ToString()));
                }
                catch (UnauthorizedAccessException)
                {
                    Model.IsAdmin = false;
                    logger.Warning("Not running in elevated mode.");
                    log(Translate("HidGuardianNotAdmin"));
                }
                catch (Exception ex)
                {
                    logger.Error(ex);
                    MessageBox.Show(ex.ToString());
                }
            }
            bool vigem = VigemDevice.IsAvailable();
            bool scp = ScpDevice.IsAvailable();
            if (vigem)
            {
                if (scp)
                {
                    logger.Info("SCPToolkit is installed only.");
                    log(Translate("ScpInstalled"));
                }
                installed = true;
            }
            else
            {
                if (scp)
                {
                    logger.Info("ViGEm is installed.");
                    log(Translate("VigemNotInstalled"));
                    installed = true;
                }
                else
                {
                    logger.Error("Neither ViGEm nor SCPToolkit is installed.");
                    string error = Translate("VigemAndScpNotInstalled");
                    log(error);
                    installed = false;
                    MessageBox.Show(error, Translate("Error"));
                }
            }
            Model.Settings = settings;
            RefreshGameControllers();

            timer.Interval = TimeSpan.FromMilliseconds(5000);
            timer.Tick += (object sender1, EventArgs e1) => { if (!settings.DisableAutoRefresh) { RefreshGameControllers(); } };
            timer.Start();

            logger.Debug("Creating keyboard controller");
            Devices.Input.Keyboard.Keyboard keyboard = new Devices.Input.Keyboard.Keyboard();
            settings.GetOrCreateInputConfiguration(keyboard.ToString(), keyboard.InputConfiguration);
            InputDevices.Instance.Add(keyboard);
            Model.Inputs.Add(new InputView(new InputViewModel(new InputModel(), keyboard, false)));
            logger.Debug("Creating mouse controller");
            Devices.Input.Mouse.Mouse mouse = new Devices.Input.Mouse.Mouse();
            settings.GetOrCreateInputConfiguration(mouse.ToString(), mouse.InputConfiguration);
            InputDevices.Instance.Add(mouse);
            Model.Inputs.Add(new InputView(new InputViewModel(new InputModel(), mouse, false)));
            foreach (var mapping in settings.Mapping)
            {
                AddController(mapping);
            }
            log(string.Format(LanguageModel.Instance.Translate("ControllerConnected"), LanguageModel.Instance.Translate("Keyboard")));
            logger.Info("Keyboard controller is connected");

            // XOutput+
            initialized = true;
            log("XOutput+ : base de " + GameControllerDb.Instance.Count + " modèles de manettes chargée.");
            profileManager = new GameProfileManager(settings, log);
            profileManager.Start();
            AutoConfigureDevices();
            UpdateAutoControllers();
        }

        public void SaveSettings()
        {
            try
            {
                if (profileManager != null)
                {
                    profileManager.SaveWith(() => settings.Save(SettingsFilePath));
                }
                else
                {
                    settings.Save(SettingsFilePath);
                }
                logger.Info("Saving settings was successful.");
                log(string.Format(Translate("SaveSettingsSuccess"), SettingsFilePath));
            }
            catch (Exception ex)
            {
                logger.Warning("Saving settings was unsuccessful.");
                logger.Warning(ex);
                string error = string.Format(Translate("SaveSettingsError"), SettingsFilePath) + Environment.NewLine + ex.Message;
                log(error);
                MessageBox.Show(error, Translate("Warning"));
            }
        }

        public void AboutPopupShow()
        {
            MessageBox.Show("XOutput+ by Iarrhi " + PlusVersion + Environment.NewLine
                + "Configuration automatique des manettes, copie de J1, profils par jeu." + Environment.NewLine + Environment.NewLine
                + "Basé sur XOutput " + UpdateChecker.Version.AppVersion + " (licence MIT) - " + Translate("AboutContent") + Environment.NewLine
                + "Base de manettes : SDL_GameControllerDB et SDL2 (licence zlib).", Translate("AboutMenu"));
        }

        public void VersionCompare(VersionCompare compare)
        {
            switch (compare)
            {
                case UpdateChecker.VersionCompare.Error:
                    logger.Warning("Failed to check latest version");
                    log(Translate("VersionCheckError"));
                    break;
                case UpdateChecker.VersionCompare.NeedsUpgrade:
                    logger.Info("New version is available");
                    log(Translate("VersionCheckNeedsUpgrade"));
                    break;
                case UpdateChecker.VersionCompare.NewRelease:
                    log(Translate("VersionCheckNewRelease"));
                    break;
                case UpdateChecker.VersionCompare.UpToDate:
                    logger.Info("Version is up-to-date");
                    log(Translate("VersionCheckUpToDate"));
                    break;
                default:
                    throw new ArgumentException(nameof(compare));
            }
        }

        public void RefreshGameControllers()
        {
            IEnumerable<SharpDX.DirectInput.DeviceInstance> instances = directInputDevices.GetInputDevices(Model.AllDevices);

            bool changed = false;
            foreach (var inputView in Model.Inputs.ToArray())
            {
                var device = inputView.ViewModel.Model.Device;
                if (device is DirectDevice && (!instances.Any(x => x.InstanceGuid == ((DirectDevice)device).Id) || !device.Connected))
                {
                    Model.Inputs.Remove(inputView);
                    InputDevices.Instance.Remove(device);
                    inputView.ViewModel.Dispose();
                    device.Dispose();
                    changed = true;
                }
            }
            foreach (var instance in instances)
            {
                if (!Model.Inputs.Select(c => c.ViewModel.Model.Device).OfType<DirectDevice>().Any(d => d.Id == instance.InstanceGuid))
                {
                    var device = directInputDevices.CreateDirectDevice(instance);
                    if (device == null)
                    {
                        continue;
                    }
                    InputConfig inputConfig = settings.GetOrCreateInputConfiguration(device.ToString(), device.InputConfiguration);
                    device.Disconnected -= DispatchRefreshGameControllers;
                    device.Disconnected += DispatchRefreshGameControllers;
                    Model.Inputs.Add(new InputView(new InputViewModel(new InputModel(), device, Model.IsAdmin)));
                    changed = true;
                }
            }
            if (changed)
            {
                foreach (var controller in Controllers.Instance.GetControllers())
                {
                    var mapper = settings.CreateMapper(controller.Mapper.Id);
                    controller.Mapper.Mappings = mapper.Mappings;
                }
                Controllers.Instance.Update(InputDevices.Instance.GetDevices());
                if (initialized)
                {
                    AutoConfigureDevices();
                    UpdateAutoControllers();
                }
            }
        }

        public void AddController(InputMapper mapper)
        {
            var gameController = new GameController(mapper ?? settings.CreateMapper(Guid.NewGuid().ToString()));
            Controllers.Instance.Add(gameController);

            var controllerView = new ControllerView(new ControllerViewModel(new ControllerModel(), gameController, Model.IsAdmin, log));
            controllerView.ViewModel.Model.CanStart = installed;
            controllerView.RemoveClicked += RemoveController;
            Model.Controllers.Add(controllerView);
            log(string.Format(LanguageModel.Instance.Translate("ControllerConnected"), gameController.DisplayName));
            if (mapper?.StartWhenConnected == true && (mapper.AutoDevice == null || IsDeviceConnected(mapper.AutoDevice)))
            {
                controllerView.ViewModel.Start();
                logger.Info($"{mapper.Name} controller is started automatically.");
            }
        }

        public void RemoveController(ControllerView controllerView)
        {
            var controller = controllerView.ViewModel.Model.Controller;
            controllerView.ViewModel.Dispose();
            controller.Dispose();
            Model.Controllers.Remove(controllerView);
            logger.Info($"{controller.ToString()} is disconnected.");
            log(string.Format(LanguageModel.Instance.Translate("ControllerDisconnected"), controller.DisplayName));
            Controllers.Instance.Remove(controller);
            settings.Mapping.RemoveAll(m => m.Id == controller.Mapper.Id);
            if (!string.IsNullOrEmpty(controller.Mapper.AutoDevice) && !settings.IgnoredDevices.Contains(controller.Mapper.AutoDevice))
            {
                // XOutput+: do not recreate it automatically, "Détecter les manettes" brings it back.
                settings.IgnoredDevices.Add(controller.Mapper.AutoDevice);
            }
        }

        public void OpenWindowsGameControllerSettings()
        {
            logger.Debug("Starting " + GameControllersSettings);
            new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = "/C " + GameControllersSettings,
                    CreateNoWindow = true,
                    UseShellExecute = false,
                },
            }.Start();
            logger.Debug("Started " + GameControllersSettings);
        }

        public void OpenSettings()
        {
            ApplicationContext context = ApplicationContext.Global.WithSingletons(settings);
            SettingsWindow settingsWindow = context.Resolve<SettingsWindow>();
            settingsWindow.ShowDialog();
        }

        public void OpenDiagnostics()
        {
            IList<IDiagnostics> elements = InputDevices.Instance.GetDevices()
                .Select(d => new InputDiagnostics(d)).OfType<IDiagnostics>().ToList();
            elements.Insert(0, new Devices.XInput.XInputDiagnostics());

            ApplicationContext context = ApplicationContext.Global.WithSingletons(new DiagnosticsModel(elements));
            DiagnosticsWindow diagnosticsWindow = context.Resolve<DiagnosticsWindow>();
            diagnosticsWindow.ShowDialog();
        }

        #region XOutput+
        public const string PlusVersion = "1.1";

        private List<DirectDevice> ConnectedDirectDevices()
        {
            return Model.Inputs.Select(v => v.ViewModel.Model.Device).OfType<DirectDevice>().Where(d => d.Connected).ToList();
        }

        private bool IsDeviceConnected(string uniqueId)
        {
            return ConnectedDirectDevices().Any(d => d.UniqueId == uniqueId);
        }

        private InputMapper FirstMapper()
        {
            return Model.Controllers.Select(c => c.ViewModel.Model.Controller.Mapper).FirstOrDefault();
        }

        private static string NameFor(DirectDevice device, string origin)
        {
            return device.DisplayName + " (" + device.ModelKey + ") [" + origin + "]";
        }

        /// <summary>
        /// Creates and starts an Xbox controller for each physical controller that has none yet.
        /// </summary>
        public void AutoConfigureDevices()
        {
            if (settings == null || !settings.AutoConfigure)
            {
                return;
            }
            bool created = MigrateAutoControllers(ConnectedDirectDevices());
            foreach (var device in ConnectedDirectDevices())
            {
                try
                {
                    if (device.IsXInputDevice || !device.IsGameController || settings.IgnoredDevices.Contains(device.UniqueId))
                    {
                        continue;
                    }
                    string id = AutoMapper.ControllerIdFor(device);
                    bool used = settings.Mapping.Any(m => m.Id == id || m.AutoDevice == device.UniqueId
                        || (m.AutoDevice == null && m.Mappings.Values.SelectMany(c => c.Mappers).Any(md => md.InputDevice == device.UniqueId)));
                    if (used)
                    {
                        continue;
                    }
                    var mapper = new InputMapper { Id = id, StartWhenConnected = true };
                    var first = FirstMapper();
                    string firstDevice = first == null ? null : AutoMapper.PrimaryDeviceId(first);
                    string firstModel = first?.AutoModel ?? ConnectedDirectDevices().FirstOrDefault(d => d.UniqueId == firstDevice)?.ModelKey;
                    if (settings.FollowFirstController && firstDevice != null && firstModel == device.ModelKey)
                    {
                        AutoMapper.CopyMapping(first, firstDevice, mapper, device);
                    }
                    else
                    {
                        AutoMapper.ApplyDefault(mapper, device);
                    }
                    mapper.Name = NameFor(device, mapper.AutoOrigin);
                    settings.Mapping.Add(mapper);
                    AddController(mapper);
                    created = true;
                    log("XOutput+ : " + device.DisplayName + " configurée automatiquement (" + mapper.AutoOrigin + ").");
                    if (mapper.AutoOrigin == AutoMapper.OriginGeneric)
                    {
                        log("   Manette inconnue : vérifie les touches avec « Modifier » puis « Configuration automatique » si besoin.");
                    }
                }
                catch (Exception ex)
                {
                    logger.Error(ex);
                    log("XOutput+ : impossible de configurer " + device.DisplayName + " : " + ex.Message);
                }
            }
            if (created)
            {
                SaveSettings();
            }
        }

        /// <summary>
        /// Removes automatic controllers made for devices that are not gamepads, and rebuilds mappings made by older rules.
        /// </summary>
        private bool MigrateAutoControllers(List<DirectDevice> devices)
        {
            bool changed = false;
            foreach (var view in Model.Controllers.ToArray())
            {
                try
                {
                    var mapper = view.ViewModel.Model.Controller.Mapper;
                    if (string.IsNullOrEmpty(mapper.AutoDevice))
                    {
                        continue;
                    }
                    var device = devices.FirstOrDefault(d => d.UniqueId == mapper.AutoDevice);
                    if (device == null)
                    {
                        continue;
                    }
                    if (!device.IsGameController || device.IsXInputDevice)
                    {
                        RemoveController(view);
                        settings.IgnoredDevices.Remove(device.UniqueId);
                        log("XOutput+ : " + device.DisplayName + " n'est pas une manette à convertir, sa manette Xbox virtuelle est supprimée.");
                        changed = true;
                        continue;
                    }
                    if (mapper.AutoVersion < AutoMapper.Version && mapper.AutoOrigin != AutoMapper.OriginManual)
                    {
                        AutoMapper.ApplyDefault(mapper, device);
                        mapper.Name = NameFor(device, mapper.AutoOrigin);
                        view.ViewModel.Model.RefreshName();
                        log("XOutput+ : configuration de " + device.DisplayName + " refaite (sticks corrigés depuis la v1.0).");
                        changed = true;
                    }
                }
                catch (Exception ex)
                {
                    logger.Error(ex);
                }
            }
            if (changed)
            {
                Controllers.Instance.Update(InputDevices.Instance.GetDevices());
            }
            return changed;
        }

        /// <summary>
        /// Starts automatic controllers when their device is plugged in, stops them when it is unplugged (frees the Xbox slot).
        /// </summary>
        public void UpdateAutoControllers()
        {
            var connected = new HashSet<string>(ConnectedDirectDevices().Select(d => d.UniqueId));
            foreach (var view in Model.Controllers.ToArray())
            {
                try
                {
                    var vm = view.ViewModel;
                    var mapper = vm.Model.Controller.Mapper;
                    if (string.IsNullOrEmpty(mapper.AutoDevice))
                    {
                        continue;
                    }
                    bool present = connected.Contains(mapper.AutoDevice);
                    if (present && !vm.Model.Started && mapper.StartWhenConnected)
                    {
                        vm.Start();
                    }
                    else if (!present && vm.Model.Started)
                    {
                        vm.Model.Controller.Stop();
                    }
                }
                catch (Exception ex)
                {
                    logger.Error(ex);
                }
            }
        }

        /// <summary>
        /// Copies the configuration of J1 onto every other controller of the same model.
        /// </summary>
        public void CopyFirstToAll()
        {
            var first = FirstMapper();
            if (first == null)
            {
                MessageBox.Show("Aucune manette J1 pour le moment.", "XOutput+");
                return;
            }
            var devices = ConnectedDirectDevices();
            string firstDevice = AutoMapper.PrimaryDeviceId(first);
            string firstModel = first.AutoModel ?? devices.FirstOrDefault(d => d.UniqueId == firstDevice)?.ModelKey;
            if (firstDevice == null || firstModel == null)
            {
                MessageBox.Show("Impossible de reconnaître la manette physique de J1. Branche-la puis réessaie.", "XOutput+");
                return;
            }
            int copied = 0, skipped = 0;
            foreach (var view in Model.Controllers.Skip(1))
            {
                var mapper = view.ViewModel.Model.Controller.Mapper;
                var device = devices.FirstOrDefault(d => d.UniqueId == AutoMapper.PrimaryDeviceId(mapper));
                if (device == null || device.ModelKey != firstModel)
                {
                    skipped++;
                    continue;
                }
                AutoMapper.CopyMapping(first, firstDevice, mapper, device);
                mapper.Name = NameFor(device, mapper.AutoOrigin);
                view.ViewModel.Model.RefreshName();
                copied++;
            }
            Controllers.Instance.Update(InputDevices.Instance.GetDevices());
            SaveSettings();
            string message = copied + " manette(s) ont reçu la configuration de J1.";
            if (skipped > 0)
            {
                message += Environment.NewLine + skipped + " ignorée(s) : modèle différent ou débranchée (elles gardent leur configuration automatique).";
            }
            log("XOutput+ : " + message.Replace(Environment.NewLine, " "));
            MessageBox.Show(message, "XOutput+");
        }

        /// <summary>
        /// Forgets the controllers removed by hand and configures every connected controller again.
        /// </summary>
        public void DetectAgain()
        {
            settings.IgnoredDevices.Clear();
            bool wasOn = settings.AutoConfigure;
            settings.AutoConfigure = true;
            RefreshGameControllers();
            AutoConfigureDevices();
            UpdateAutoControllers();
            settings.AutoConfigure = wasOn;
        }

        public void OpenGameProfiles(Window owner)
        {
            new GameProfilesWindow(settings, profileManager, SaveSettings) { Owner = owner }.ShowDialog();
        }
        #endregion

        private string Translate(string key)
        {
            return LanguageModel.Instance.Translate(key);
        }

        private void DispatchRefreshGameControllers(object sender, DeviceDisconnectedEventArgs e)
        {
            Thread delayThread = new Thread(() =>
            {
                Thread.Sleep(1000);
                dispatcher.Invoke(RefreshGameControllers);
            })
            {
                Name = "Device list refresh delay",
                IsBackground = true
            };
            delayThread.Start();
        }
    }
}
