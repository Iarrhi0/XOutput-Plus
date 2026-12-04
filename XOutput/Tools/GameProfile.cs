using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Threading;
using XOutput.Devices;
using XOutput.Devices.Input;
using XOutput.Devices.Mapper;
using XOutput.Devices.XInput;
using XOutput.Logging;

namespace XOutput.Tools
{
    /// <summary>
    /// XOutput+: a controller configuration used while a given game is running.
    /// </summary>
    public sealed class GameProfile
    {
        public string Name { get; set; }
        /// <summary>
        /// Executable file name, for example "PES2021.exe".
        /// </summary>
        public string Exe { get; set; }
        /// <summary>
        /// Saved configuration of every Xbox controller (same ids as the main configuration).
        /// </summary>
        public List<InputMapper> Mapping { get; set; } = new List<InputMapper>();

        public override string ToString()
        {
            return Name + "   (" + Exe + ")";
        }
    }

    /// <summary>
    /// XOutput+: watches running games and switches the controller configuration automatically.
    /// </summary>
    public sealed class GameProfileManager
    {
        private static readonly ILogger logger = LoggerFactory.GetLogger(typeof(GameProfileManager));

        private readonly Settings settings;
        private readonly Action<string> log;
        private readonly DispatcherTimer timer = new DispatcherTimer();
        private Dictionary<string, string> defaultSnapshot;

        public GameProfile ActiveProfile { get; private set; }
        public event Action ActiveProfileChanged;

        public GameProfileManager(Settings settings, Action<string> log)
        {
            this.settings = settings;
            this.log = log;
            timer.Interval = TimeSpan.FromSeconds(2);
            timer.Tick += (s, e) => Check();
        }

        public void Start() => timer.Start();
        public void Stop() => timer.Stop();

        /// <summary>
        /// Looks for a running game that has a profile.
        /// </summary>
        public void Check()
        {
            GameProfile found = null;
            try
            {
                if (settings.GameProfiles.Count > 0)
                {
                    var running = new HashSet<string>(Process.GetProcesses().Select(p => SafeName(p)), StringComparer.OrdinalIgnoreCase);
                    found = settings.GameProfiles.FirstOrDefault(g => !string.IsNullOrEmpty(g.Exe) && running.Contains(Path.GetFileNameWithoutExtension(g.Exe)));
                }
            }
            catch (Exception ex)
            {
                logger.Warning(ex);
                return;
            }
            if (found == ActiveProfile)
            {
                return;
            }
            try
            {
                if (ActiveProfile == null)
                {
                    defaultSnapshot = Snapshot();
                }
                else
                {
                    Restore(defaultSnapshot);
                }
                ActiveProfile = null;
                if (found != null)
                {
                    Apply(found.Mapping);
                    ActiveProfile = found;
                    log("Jeu détecté : " + found.Exe + " → profil « " + found.Name + " » appliqué.");
                }
                else
                {
                    defaultSnapshot = null;
                    log("Jeu fermé → profil « Défaut » rétabli.");
                }
            }
            catch (Exception ex)
            {
                logger.Error(ex);
                log("Erreur pendant le changement de profil, retour au profil « Défaut ». " + ex.Message);
                try { Restore(defaultSnapshot); } catch { }
                ActiveProfile = null;
                defaultSnapshot = null;
            }
            ActiveProfileChanged?.Invoke();
        }

        /// <summary>
        /// Current configuration of every controller (deep copy).
        /// </summary>
        public List<InputMapper> CopyCurrent()
        {
            return settings.Mapping.Select(m => new InputMapper
            {
                Id = m.Id,
                Name = m.Name,
                StartWhenConnected = m.StartWhenConnected,
                ForceFeedbackDevice = m.ForceFeedbackDevice,
                AutoDevice = m.AutoDevice,
                AutoModel = m.AutoModel,
                AutoOrigin = m.AutoOrigin,
                Mappings = Clone(m.Mappings),
            }).ToList();
        }

        /// <summary>
        /// Runs <paramref name="save"/> with the default configuration in place, and stores the current one in the active profile.
        /// </summary>
        public void SaveWith(Action save)
        {
            if (ActiveProfile == null || defaultSnapshot == null)
            {
                save();
                return;
            }
            ActiveProfile.Mapping = CopyCurrent();
            var current = Snapshot();
            foreach (var mapper in settings.Mapping)
            {
                if (defaultSnapshot.TryGetValue(mapper.Id, out string json))
                {
                    mapper.Mappings = Deserialize(json);
                }
            }
            try
            {
                save();
            }
            finally
            {
                foreach (var mapper in settings.Mapping)
                {
                    if (current.TryGetValue(mapper.Id, out string json))
                    {
                        mapper.Mappings = Deserialize(json);
                    }
                }
                Reattach();
            }
        }

        private void Apply(IEnumerable<InputMapper> profile)
        {
            foreach (var controller in Controllers.Instance.GetControllers())
            {
                var saved = profile?.FirstOrDefault(m => m.Id == controller.Mapper.Id);
                if (saved?.Mappings != null && saved.Mappings.Count > 0)
                {
                    controller.Mapper.Mappings = Clone(saved.Mappings);
                }
            }
            Reattach();
        }

        private void Restore(Dictionary<string, string> snapshot)
        {
            if (snapshot == null)
            {
                return;
            }
            foreach (var controller in Controllers.Instance.GetControllers())
            {
                if (snapshot.TryGetValue(controller.Mapper.Id, out string json))
                {
                    controller.Mapper.Mappings = Deserialize(json);
                }
            }
            Reattach();
        }

        private static void Reattach()
        {
            Controllers.Instance.Update(InputDevices.Instance.GetDevices());
        }

        private Dictionary<string, string> Snapshot()
        {
            var result = new Dictionary<string, string>();
            foreach (var mapper in settings.Mapping)
            {
                result[mapper.Id] = JsonConvert.SerializeObject(mapper.Mappings);
            }
            return result;
        }

        private static Dictionary<XInputTypes, MapperDataCollection> Clone(Dictionary<XInputTypes, MapperDataCollection> mappings)
        {
            return Deserialize(JsonConvert.SerializeObject(mappings));
        }

        private static Dictionary<XInputTypes, MapperDataCollection> Deserialize(string json)
        {
            return JsonConvert.DeserializeObject<Dictionary<XInputTypes, MapperDataCollection>>(json) ?? new Dictionary<XInputTypes, MapperDataCollection>();
        }

        private static string SafeName(Process process)
        {
            try { return process.ProcessName; }
            catch { return ""; }
            finally { process.Dispose(); }
        }
    }
}
