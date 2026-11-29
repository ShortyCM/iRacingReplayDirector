using iRacingReplayDirector.Phases.Capturing;
using iRacingSDK.Support;
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Reflection;

//TODO: Add plugin management form to main app
//TODO: Discover overlay plugins, and show list in form
//TODO: Allow user to 'select' a plugin, and use that plugin during transcoding
//TODO: Show the plugin's settings & allow user to change.
//TODO: Move all leaderboard graphiccs into plugin
//TODO: Create plugin test app - to draw on a single bitmap
//TODO: Creating publishing model - allow app to install different versions of plugin.
//TODO: Ensure good error feedback if plugin missing stuff (eg: Graphics field)
//TODO: Move support files from overlayplugin to plugin base
//TODO: Add lots more style helpers
//TODO: Additional meta data for plugin - name, description, author, etc. - use assembly attributes
//TODO: Extract timing logic into seperate methods

namespace iRacingReplayDirector
{
    public class PluginProxy
    {
        static readonly string PluginPath = Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "plugins\\");
        const string StandardOverlayDirectory = "iRacingDirector.Plugin.StandardOverlays";
        const string StandardOverlaysName = "StandardOverlays";
        const string RetiredOverlayName = "JockeOverlays";

        dynamic plugin;
        Type pluginType;
        readonly Action<long, long> timedRaceOverlay;
        readonly Action<long> radioOverlay;
        readonly int fastestLapCardSeconds = 15;
        OverlayData data;
        long timestamp;
        readonly Func<Type, object> CreateInstance = t => Activator.CreateInstance(t);
        readonly Type pluginSettingsType;

        public static string[] Names
        {
            get
            {
                return System.IO.Directory.EnumerateDirectories(PluginPath)
                    .Select(t => t.Substring(PluginPath.Length))
                    .Where(t => !string.Equals(t, RetiredOverlayName, StringComparison.OrdinalIgnoreCase))
                    .Select(t => t == StandardOverlayDirectory ? StandardOverlaysName : t)
                    .ToArray();
            }
        }

        public long Duration
        {
            get
            {
                return (long)(data.LeaderBoards.Last().StartTime * TimeSpan.TicksPerSecond);
            }
        }

        public PluginProxy(string pluginName)
        {
            pluginName = ResolveName(pluginName);
            if (!pluginName.ToLower().EndsWith(".dll"))
                pluginName = Path.Combine(PluginPath, pluginName, pluginName + ".dll");

            try
            {
                TraceInfo.WriteLine("Trying to load overlay plugin:{0}", pluginName);
                var an = AssemblyName.GetAssemblyName(pluginName);
                var assembly = Assembly.Load(an);
                TraceInfo.WriteLine("Plugin {0} successfully loaded", pluginName);

                pluginType = assembly.GetTypes()
                    .Where(t => !t.IsInterface)
                    .Where(t => !t.IsAbstract)
                    .FirstOrDefault(t => t.FullName.EndsWith(".MyPlugin"));

                plugin = Activator.CreateInstance(pluginType);

                var timedOverlay = pluginType.GetMethod("RaceOverlay", new[] { typeof(long), typeof(long) });
                if (timedOverlay != null && !timedOverlay.IsStatic && timedOverlay.ReturnType == typeof(void))
                    timedRaceOverlay = (Action<long, long>)timedOverlay.CreateDelegate(typeof(Action<long, long>), (object)plugin);

                var radio = pluginType.GetMethod("RadioOverlay", new[] { typeof(long) });
                if (radio != null && !radio.IsStatic && radio.ReturnType == typeof(void))
                    radioOverlay = (Action<long>)radio.CreateDelegate(typeof(Action<long>), (object)plugin);

                var fastestLapDuration = pluginType.GetField("FastestLapCardSeconds", BindingFlags.Public | BindingFlags.Static);
                if (fastestLapDuration != null && fastestLapDuration.IsLiteral && fastestLapDuration.FieldType == typeof(int))
                    fastestLapCardSeconds = (int)fastestLapDuration.GetRawConstantValue();

                var x = assembly.GetTypes();

                pluginSettingsType = assembly.GetTypes()
                    .Where(t => !t.IsInterface)
                    .FirstOrDefault(t => t.FullName.EndsWith(".Settings"));
            }catch (Exception ex)
            {
                TraceDebug.WriteLine(ex.ToString());
            }
            
        }

        internal static string ResolveName(string pluginName)
        {
            return string.IsNullOrWhiteSpace(pluginName) ||
                string.Equals(pluginName, RetiredOverlayName, StringComparison.OrdinalIgnoreCase)
                ? StandardOverlaysName : pluginName;
        }

        public void DrawIntroFlashCard(long duration)
        {
            plugin.IntroFlashCard(duration, this.timestamp);
        }

        public void DrawOutroFlashCard(long duration, long period)
        {
            plugin.OutroFlashCard(duration, period);
        }

        internal void DrawRadioOverlay(Graphics graphics, long timestamp)
        {
            if (radioOverlay == null)
                return;

            SetGraphics(graphics);
            radioOverlay(timestamp);
        }

        public void SetGraphics(Graphics graphics)
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.CompositingQuality = CompositingQuality.HighQuality;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;

            plugin.Graphics = graphics;
        }

        public void SetReplayConfig(string filePath)
        {
            SetReplayConfig(OverlayData.FromFile(filePath));
        }

        public PluginProxySettings[] GetSettingsList()
        {
            if (pluginSettingsType == null)
                return null;

            var fields = pluginSettingsType.GetFields(BindingFlags.GetField | BindingFlags.Static | BindingFlags.Public | BindingFlags.GetProperty);
            return fields.Select(f =>
            {
                var descAttr = (dynamic)f.GetCustomAttributes().FirstOrDefault(d => d.GetType().Name.EndsWith("DescriptionAttribute"));
                return new PluginProxySettings
                {
                    Name = "StandardOverlay.{0}".F(f.Name),
                    Value = f.GetValue(null),
                    Type = f.FieldType,
                    Description = descAttr == null ? "" : descAttr.Description
                };
            }).ToArray();
        }

        public void SetReplayConfig(OverlayData data)
        {
            if (ReferenceEquals(this.data, data))
                return;

            this.data = data;
            SetEventData();
            var broadcastField = pluginType.GetField("Broadcast");
            if (broadcastField != null)
                broadcastField.SetValue(plugin, data.Broadcast);

            var classLabelsField = pluginType.GetField("ClassLabels");
            if (classLabelsField != null)
                classLabelsField.SetValue(plugin, Settings.Default.F1StyleClassLabels);
        }

        public void InjectFields(long timestamp, string[] perferredDriverNames)
        {
            this.timestamp = timestamp;

            SetLeaderboard();
            SetCamDriver();
            SetMessageSet();
            SetFastLap();
            SetPreferredDriver(perferredDriverNames);
        }

        private void SetPreferredDriver(string[] perferredDriverNames)
        {
            var drivers = perferredDriverNames
                .Select(n => n.ToLower())
                .Select(n => data.SessionData.DriverInfo.Drivers.FirstOrDefault(d => d.UserName.ToLower() == n))
                .Where(d => d != null)
                .Select(d => new OverlayData.Driver { UserName = d.UserName, CarIdx = (int)d.CarIdx, CarNumber = d.CarNumber })
                .ToArray();

            CreateAndAssignInstance("PreferredDriverNames", false, type =>
            {
                var instance = Activator.CreateInstance(type, drivers.Length);
                var x = instance.GetType().GetMethod("Set");

                for (var i = 0; i < drivers.Length; i++)
                {
                    var driverInstance = CreateDriverInstance(instance.GetType().GetElementType(), drivers[i]);

                    x.Invoke(instance, new object[] { i, driverInstance });

                }
                return instance;
            });
        }


        void SetEventData()
        {
            var eventDataField = pluginType.GetField("EventData");
            var eventDataType = eventDataField.FieldType;
            var instance = Activator.CreateInstance(eventDataType, data.SessionData);

            eventDataField.SetValue(plugin, instance);
        }

        object CreateAndAssignInstance(string fieldName, bool setToNull = false, Func<Type, object> createInstance = null)
        {
            var field = pluginType.GetField(fieldName);

            if (field == null)
                return null;

            if (setToNull)
            {
                field.SetValue(plugin, null);
                return null;
            }

            var instance = createInstance == null ? Activator.CreateInstance(field.FieldType) : createInstance(field.FieldType);
            field.SetValue(plugin, instance);
            return instance;
        }

        object CreateAndAssignInstance(string fieldName, bool setToNull = false, Action<object> createInstance = null)
        {
            return CreateAndAssignInstance(fieldName, setToNull, t =>
            {
                var instance = Activator.CreateInstance(t);
                createInstance(instance);
                return instance;
            });
        }

        void SetLeaderboard()
        {
            var seconds = TimeSpan.FromTicks(timestamp).TotalSeconds;
            var lb = data.LeaderBoards.LastOrDefault(t => t.StartTime <= seconds);
            if (lb == null)
                lb = data.LeaderBoards.FirstOrDefault();

            var leaderboardInstance = CreateAndAssignInstance("LeaderBoard", lb == null, CreateInstance);

            if (leaderboardInstance == null)
                return;

            SetField(leaderboardInstance, "RacePosition", lb.RacePosition);
            SetField(leaderboardInstance, "LapCounter", lb.LapCounter);

            var driversDataField = leaderboardInstance.GetType().GetField("Drivers");
            var driversDataArrayType = driversDataField.FieldType;
            var driversDataType = driversDataArrayType.GetElementType();

            var driversInstance = Activator.CreateInstance(driversDataArrayType, lb.Drivers.Length);
            var x = driversInstance.GetType().GetMethod("Set");
            SetField(leaderboardInstance, "Drivers", driversInstance);

            for (var i = 0; i < lb.Drivers.Length; i++)
            {
                var driverInstance = CreateDriverInstance(driversDataType, lb.Drivers[i]);

                x.Invoke(driversInstance, new object[] { i, driverInstance });

            }
        }

        object CreateDriverInstance(Type driversDataType, OverlayData.Driver driver)
        {
            var driverInstance = Activator.CreateInstance(driversDataType);

            AssignDriverInstance(driverInstance, driver);

            return driverInstance;
        }

        void AssignDriverInstance(object driverInstance, OverlayData.Driver driver)
        {
            SetField(driverInstance, "CarNumber", driver.CarNumber);
            SetField(driverInstance, "UserName", driver.UserName);
            SetField(driverInstance, "PitStopCount", driver.PitStopCount);
            SetField(driverInstance, "ShortName", driver.ShortName);
            SetField(driverInstance, "Position", driver.Position);
            var drivers = data.SessionData.DriverInfo.Drivers;
            var details = driver.CarIdx >= 0
                ? drivers.FirstOrDefault(d => d.CarIdx == driver.CarIdx)
                : drivers.FirstOrDefault(d => !d.IsPaceCar && d.IsSpectator == 0 &&
                    d.CarNumber == driver.CarNumber && d.UserName == driver.UserName)
                    ?? drivers.FirstOrDefault(d => !d.IsPaceCar && d.IsSpectator == 0 && d.CarNumber == driver.CarNumber);
            SetField(driverInstance, "DriverDetails", details);
        }

        public void SetCamDriver()
        {
            var seconds = TimeSpan.FromTicks(timestamp).TotalSeconds;
            var cd = data.CamDrivers.LastOrDefault(t => t.StartTime <= seconds);
            if (cd == null)
                cd = data.CamDrivers.FirstOrDefault();

            CreateAndAssignInstance("CamDriver", cd == null, instance => AssignDriverInstance(instance, cd.CurrentDriver));
        }

        void SetMessageSet()
        {
            var seconds = TimeSpan.FromTicks(timestamp).TotalSeconds;
            var cd = data.MessageStates.LastOrDefault(t => t.Time <= seconds);

            CreateAndAssignInstance("MessageSet", cd == null, instance =>
            {
                SetField(instance, "Time", cd.Time);
                SetField(instance, "Messages", cd.Messages);
            });
        }

        void SetFastLap()
        {
            var timeInSeconds = TimeSpan.FromTicks(timestamp).TotalSeconds;
            var cd = data.FastestLaps.LastOrDefault(t => t.StartTime <= timeInSeconds);

            CreateAndAssignInstance("FastLap", cd == null || cd.StartTime + fastestLapCardSeconds <= timeInSeconds, instance =>
            {
                SetField(instance, "Time", cd.Time);

                var driverType = instance.GetType().GetField("Driver").FieldType;
                SetField(instance, "Driver", CreateDriverInstance(driverType, cd.Driver));
            });
            var hasClassRecords = data.Broadcast != null && data.Broadcast.BestLaps.Count > 0;
            CreateAndAssignInstance("FastestLapHolder", cd == null || hasClassRecords, instance => AssignDriverInstance(instance, cd.Driver));
        }

        void SetField(object instance, string name, object value)
        {
            instance
                .GetType()
                .GetField(name)
                .SetValue(instance, value);
        }

        public void RaceOverlay()
        {
            plugin.RaceOverlay(timestamp);
        }

        internal void RaceOverlay(long elapsed)
        {
            if (timedRaceOverlay != null)
                timedRaceOverlay(timestamp, elapsed);
            else
                RaceOverlay();
        }
    }
}
