using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using XOutput.Logging;

namespace XOutput.Tools
{
    /// <summary>
    /// One known controller layout from the SDL databases (XOutput+).
    /// </summary>
    public sealed class GameControllerDbEntry
    {
        public string Name { get; set; }
        /// <summary>
        /// SDL target name (a, b, leftx, dpup...) to SDL source token (b0, a1, +a2, h0.4, a3~...).
        /// </summary>
        public Dictionary<string, string> Bindings { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Offline database of controller layouts, keyed by USB vendor/product id (XOutput+).
    /// The embedded copy comes from SDL_GameControllerDB and SDL2 (zlib license).
    /// A "gamecontrollerdb.txt" file next to the exe is read first, so the list can be updated without rebuilding.
    /// </summary>
    public sealed class GameControllerDb
    {
        private static readonly ILogger logger = LoggerFactory.GetLogger(typeof(GameControllerDb));
        private static GameControllerDb instance;
        public static GameControllerDb Instance => instance ?? (instance = Load());

        private readonly Dictionary<string, List<GameControllerDbEntry>> entries = new Dictionary<string, List<GameControllerDbEntry>>();

        /// <summary>
        /// Number of different controller models.
        /// </summary>
        public int Count => entries.Count;

        /// <summary>
        /// Finds the layout of a controller. When several layouts share the same ids,
        /// the one with the same name wins, otherwise each button takes the most common binding.
        /// </summary>
        public GameControllerDbEntry Find(int vendorId, int productId, string productName)
        {
            if (!entries.TryGetValue(Key(vendorId, productId), out var list) || list.Count == 0)
            {
                return null;
            }
            if (list.Count == 1)
            {
                return list[0];
            }
            string name = (productName ?? "").Trim();
            var byName = list.FirstOrDefault(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase));
            if (byName != null)
            {
                return byName;
            }
            var merged = new GameControllerDbEntry { Name = list[0].Name };
            foreach (var target in list.SelectMany(e => e.Bindings.Keys).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var best = list.Where(e => e.Bindings.ContainsKey(target))
                    .GroupBy(e => e.Bindings[target], StringComparer.OrdinalIgnoreCase)
                    .OrderByDescending(g => g.Count())
                    .First();
                if (best.Count() * 2 >= list.Count(e => e.Bindings.ContainsKey(target)))
                {
                    merged.Bindings[target] = best.Key;
                }
            }
            return merged;
        }

        public static string Key(int vendorId, int productId)
        {
            return vendorId.ToString("x4") + ":" + productId.ToString("x4");
        }

        private static GameControllerDb Load()
        {
            var db = new GameControllerDb();
            try
            {
                string external = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "gamecontrollerdb.txt");
                if (File.Exists(external))
                {
                    db.Parse(File.ReadAllLines(external), true);
                }
                using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("XOutput.Resources.ControllerDb.gamecontrollerdb.txt"))
                {
                    if (stream != null)
                    {
                        using (var reader = new StreamReader(stream))
                        {
                            db.Parse(reader.ReadToEnd().Split('\n'), false);
                        }
                    }
                }
                logger.Info("Controller database loaded: " + db.Count + " models");
            }
            catch (Exception ex)
            {
                logger.Error("Controller database could not be loaded");
                logger.Error(ex);
            }
            return db;
        }

        /// <summary>
        /// Parses SDL mapping lines. Ids already defined by a preferred source (external file) are kept as they are.
        /// </summary>
        public void Parse(IEnumerable<string> lines, bool preferred)
        {
            var lockedKeys = new HashSet<string>(entries.Keys);
            foreach (var raw in lines)
            {
                var line = raw.Trim();
                if (line.Length < 34 || line.StartsWith("#"))
                {
                    continue;
                }
                var parts = line.Split(',');
                if (parts.Length < 3)
                {
                    continue;
                }
                if (line.IndexOf("platform:", StringComparison.OrdinalIgnoreCase) >= 0 && line.IndexOf("platform:Windows", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }
                if (!TryReadIds(parts[0].Trim(), out int vid, out int pid))
                {
                    continue;
                }
                string key = Key(vid, pid);
                if (!preferred && lockedKeys.Contains(key))
                {
                    continue;
                }
                var entry = new GameControllerDbEntry { Name = parts[1].Trim() };
                for (int i = 2; i < parts.Length; i++)
                {
                    int colon = parts[i].IndexOf(':');
                    if (colon <= 0)
                    {
                        continue;
                    }
                    string target = parts[i].Substring(0, colon).Trim();
                    string source = parts[i].Substring(colon + 1).Trim();
                    if (target == "platform" || target == "crc" || source.Length == 0 || entry.Bindings.ContainsKey(target))
                    {
                        continue;
                    }
                    entry.Bindings[target] = source;
                }
                if (!entries.TryGetValue(key, out var list))
                {
                    list = new List<GameControllerDbEntry>();
                    entries[key] = list;
                }
                list.Add(entry);
            }
        }

        /// <summary>
        /// Reads vendor and product ids from an SDL GUID.
        /// New format: bus(2) crc(2) vendor(2) 0000 product(2) 0000 ... (all little endian).
        /// Legacy DirectInput format: vendor(2) product(2) ... ending with "PIDVID" (504944564944).
        /// </summary>
        public static bool TryReadIds(string guid, out int vendorId, out int productId)
        {
            vendorId = 0;
            productId = 0;
            if (guid.Length != 32)
            {
                return false;
            }
            guid = guid.ToLowerInvariant();
            if (guid.EndsWith("504944564944"))
            {
                return TryReadLe16(guid, 0, out vendorId) && TryReadLe16(guid, 4, out productId);
            }
            return TryReadLe16(guid, 8, out vendorId) && TryReadLe16(guid, 16, out productId) && vendorId != 0;
        }

        private static bool TryReadLe16(string hex, int index, out int value)
        {
            value = 0;
            if (!int.TryParse(hex.Substring(index, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int low) ||
                !int.TryParse(hex.Substring(index + 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int high))
            {
                return false;
            }
            value = (high << 8) | low;
            return true;
        }
    }
}
