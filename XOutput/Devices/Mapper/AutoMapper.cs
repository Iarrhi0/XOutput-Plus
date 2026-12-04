using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using XOutput.Devices.Input;
using XOutput.Devices.Input.DirectInput;
using XOutput.Devices.XInput;
using XOutput.Logging;
using XOutput.Tools;

namespace XOutput.Devices.Mapper
{
    /// <summary>
    /// XOutput+: builds Xbox 360 mappings automatically for DirectInput controllers.
    /// </summary>
    public static class AutoMapper
    {
        public const string OriginDatabase = "Base SDL";
        public const string OriginCopy = "Copie J1";
        public const string OriginGeneric = "À vérifier";
        public const string OriginManual = "Manuel";

        private static readonly ILogger logger = LoggerFactory.GetLogger(typeof(AutoMapper));

        /// <summary>
        /// Standard layout of most generic USB gamepads (DragonRise and clones), used when the model is unknown.
        /// </summary>
        private const string GenericLayout = "a:b2,b:b1,x:b3,y:b0,leftshoulder:b4,rightshoulder:b5,lefttrigger:b6,righttrigger:b7,back:b8,start:b9,leftstick:b10,rightstick:b11,leftx:a0,lefty:a1,rightx:a2,righty:a3,dpup:h0.1,dpdown:h0.4,dpleft:h0.8,dpright:h0.2";

        private static readonly Dictionary<string, XInputTypes> targets = new Dictionary<string, XInputTypes>(StringComparer.OrdinalIgnoreCase)
        {
            { "a", XInputTypes.A }, { "b", XInputTypes.B }, { "x", XInputTypes.X }, { "y", XInputTypes.Y },
            { "leftshoulder", XInputTypes.L1 }, { "rightshoulder", XInputTypes.R1 },
            { "leftstick", XInputTypes.L3 }, { "rightstick", XInputTypes.R3 },
            { "start", XInputTypes.Start }, { "back", XInputTypes.Back }, { "guide", XInputTypes.Home },
            { "leftx", XInputTypes.LX }, { "lefty", XInputTypes.LY }, { "rightx", XInputTypes.RX }, { "righty", XInputTypes.RY },
            { "lefttrigger", XInputTypes.L2 }, { "righttrigger", XInputTypes.R2 },
            { "dpup", XInputTypes.UP }, { "dpdown", XInputTypes.DOWN }, { "dpleft", XInputTypes.LEFT }, { "dpright", XInputTypes.RIGHT },
        };

        /// <summary>
        /// Id given to the controller created automatically for a device: stable, so game profiles find it again.
        /// </summary>
        public static string ControllerIdFor(DirectDevice device)
        {
            return "auto-" + device.UniqueId;
        }

        /// <summary>
        /// Fills <paramref name="mapper"/> from the database, or from the generic layout when the model is unknown.
        /// </summary>
        public static void ApplyDefault(InputMapper mapper, DirectDevice device)
        {
            var entry = GameControllerDb.Instance.Find(device.VendorId, device.ProductId, device.DisplayName);
            mapper.AutoDevice = device.UniqueId;
            mapper.AutoModel = device.ModelKey;
            if (entry != null && Apply(mapper, device, entry.Bindings) >= 6)
            {
                mapper.AutoOrigin = OriginDatabase;
                logger.Info($"{device.DisplayName} ({device.ModelKey}) mapped from database entry '{entry.Name}'");
                return;
            }
            Apply(mapper, device, ParseLayout(GenericLayout));
            mapper.AutoOrigin = OriginGeneric;
            logger.Info($"{device.DisplayName} ({device.ModelKey}) is unknown, generic layout applied");
        }

        /// <summary>
        /// Copies the mapping of <paramref name="source"/> (made for <paramref name="sourceDeviceId"/>) onto <paramref name="target"/> for <paramref name="device"/>.
        /// Only works well for controllers of the same model.
        /// </summary>
        public static void CopyMapping(InputMapper source, string sourceDeviceId, InputMapper target, DirectDevice device)
        {
            var copy = new Dictionary<XInputTypes, MapperDataCollection>();
            foreach (var type in XInputHelper.Instance.Values)
            {
                var from = source.GetMapping(type);
                var list = new List<MapperData>();
                foreach (var md in from.Mappers.Where(m => m.InputDevice == sourceDeviceId))
                {
                    var src = device.Sources.FirstOrDefault(s => s.Offset.ToString() == md.InputType);
                    if (src == null)
                    {
                        continue;
                    }
                    list.Add(new MapperData { Source = src, MinValue = md.MinValue, MaxValue = md.MaxValue, Deadzone = md.Deadzone });
                }
                if (list.Count == 0)
                {
                    list.Add(Disabled(type));
                }
                copy[type] = new MapperDataCollection(list, from.CenterPoint < 0 ? 0 : from.CenterPoint);
            }
            target.Mappings = copy;
            target.AutoDevice = device.UniqueId;
            target.AutoModel = device.ModelKey;
            target.AutoOrigin = OriginCopy;
        }

        /// <summary>
        /// Finds the physical controller mostly used by a mapper (for J1 made by hand).
        /// </summary>
        public static string PrimaryDeviceId(InputMapper mapper)
        {
            if (!string.IsNullOrEmpty(mapper.AutoDevice))
            {
                return mapper.AutoDevice;
            }
            return mapper.Mappings.Values
                .SelectMany(c => c.Mappers)
                .Select(m => m.InputDevice)
                .Where(id => !string.IsNullOrEmpty(id) && Guid.TryParse(id, out _))
                .GroupBy(id => id)
                .OrderByDescending(g => g.Count())
                .Select(g => g.Key)
                .FirstOrDefault();
        }

        public static Dictionary<string, string> ParseLayout(string layout)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var part in layout.Split(','))
            {
                int colon = part.IndexOf(':');
                if (colon > 0)
                {
                    result[part.Substring(0, colon).Trim()] = part.Substring(colon + 1).Trim();
                }
            }
            return result;
        }

        /// <summary>
        /// Applies SDL bindings. Returns the number of Xbox inputs that could be mapped.
        /// </summary>
        public static int Apply(InputMapper mapper, DirectDevice device, IDictionary<string, string> bindings)
        {
            var buttons = device.Sources.Where(s => s.Type == InputSourceTypes.Button).OrderBy(s => s.Offset).ToList();
            var axes = device.Sources.Where(s => s.IsAxis || s.Type == InputSourceTypes.Slider).OrderBy(s => s.Offset).ToList();
            var hats = device.Sources.Where(s => s.Type == InputSourceTypes.Dpad).ToList();
            var mappings = new Dictionary<XInputTypes, MapperDataCollection>();
            int mapped = 0;
            foreach (var type in XInputHelper.Instance.Values)
            {
                MapperData data = null;
                var name = targets.FirstOrDefault(t => t.Value == type).Key;
                if (name != null && bindings.TryGetValue(name, out string token))
                {
                    data = Build(type, token, buttons, axes, hats);
                }
                if (data == null)
                {
                    data = Disabled(type);
                }
                else
                {
                    mapped++;
                }
                mappings[type] = new MapperDataCollection(data);
            }
            mapper.Mappings = mappings;
            return mapped;
        }

        private static MapperData Disabled(XInputTypes type)
        {
            double value = type.GetDisableValue();
            return new MapperData { Source = DisabledInputSource.Instance, MinValue = value, MaxValue = value };
        }

        private static MapperData Build(XInputTypes type, string token, List<InputSource> buttons, List<InputSource> axes, List<InputSource> hats)
        {
            token = token.Trim();
            bool invert = token.EndsWith("~");
            if (invert)
            {
                token = token.Substring(0, token.Length - 1);
            }
            char half = ' ';
            if (token.StartsWith("+") || token.StartsWith("-"))
            {
                half = token[0];
                token = token.Substring(1);
            }
            if (token.Length < 2)
            {
                return null;
            }
            InputSource source = null;
            bool isAxisSource = false;
            if (token[0] == 'b' && int.TryParse(token.Substring(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int b))
            {
                source = b < buttons.Count ? buttons[b] : null;
            }
            else if (token[0] == 'a' && int.TryParse(token.Substring(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int a))
            {
                source = a < axes.Count ? axes[a] : null;
                isAxisSource = true;
            }
            else if (token[0] == 'h')
            {
                var hat = token.Substring(1).Split('.');
                if (hat.Length == 2 && int.TryParse(hat[0], out int h) && int.TryParse(hat[1], out int mask))
                {
                    int dir = mask == 1 ? 0 : mask == 4 ? 1 : mask == 8 ? 2 : mask == 2 ? 3 : -1;
                    if (dir >= 0)
                    {
                        source = hats.FirstOrDefault(s => s.Offset == 1000 + h * 4 + dir);
                    }
                }
            }
            if (source == null)
            {
                return null;
            }
            double min = 0, max = 1;
            if (isAxisSource)
            {
                if (half == '+') { min = 0.5; max = 1; }
                else if (half == '-') { min = 0.5; max = 0; }
                if (type == XInputTypes.LY || type == XInputTypes.RY)
                {
                    // DirectInput Y axis grows downwards, Xbox Y axis grows upwards.
                    double t = min; min = max; max = t;
                }
            }
            else if (type.IsAxis())
            {
                // A button cannot drive a full stick axis.
                return null;
            }
            if (invert)
            {
                double t = min; min = max; max = t;
            }
            return new MapperData { Source = source, MinValue = min, MaxValue = max, Deadzone = 0 };
        }
    }
}
