using System;
using System.Collections.Specialized;
using System.Configuration;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Threading;
using System.Xml;

namespace iRacingReplayDirector
{
    internal sealed class IracingReplayDirectorProvider : SettingsProvider
    {
        private const string SettingsFileName = "iracing-replay-director.settings";
        private static readonly string SettingsDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "iRacingReplayDirector");
        internal static readonly string SettingsPath = Path.Combine(SettingsDirectory, SettingsFileName);

        public override string ApplicationName { get; set; }

        public override void Initialize(string name, NameValueCollection config)
        {
            base.Initialize("iRacingReplayDirector", config);
        }

        public override SettingsPropertyValueCollection GetPropertyValues(SettingsContext context, SettingsPropertyCollection properties)
        {
            XmlDocument settings = null;
            WithSettingsLock(() => settings = LoadSettings());

            var values = new SettingsPropertyValueCollection();
            foreach (SettingsProperty property in properties)
            {
                var node = settings.DocumentElement[property.Name];
                values.Add(new SettingsPropertyValue(property)
                {
                    SerializedValue = node == null ? property.DefaultValue ?? "" : node.InnerText,
                    IsDirty = false
                });
            }
            return values;
        }

        public override void SetPropertyValues(SettingsContext context, SettingsPropertyValueCollection values)
        {
            var changes = values.Cast<SettingsPropertyValue>().Where(value => value.IsDirty).ToArray();
            if (changes.Length == 0)
                return;

            WithSettingsLock(() =>
            {
                var settings = LoadSettings();
                foreach (var change in changes)
                    SetValue(settings, change.Name, Convert.ToString(change.SerializedValue));
                SaveSettings(settings);
            });
        }

        private static XmlDocument LoadSettings()
        {
            if (File.Exists(SettingsPath))
            {
                var existing = ReadXml(SettingsPath);
                if (existing.DocumentElement == null || existing.DocumentElement.Name != "Settings")
                    throw new InvalidDataException("Invalid Replay Director settings file.");
                return existing;
            }

            var settings = MigrateLegacySettings(SettingsDirectory,
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
            SaveSettings(settings);
            return settings;
        }

        internal static XmlDocument MigrateLegacySettings(string settingsDirectory, string documentsDirectory)
        {
            var settings = new XmlDocument();
            settings.AppendChild(settings.CreateElement("Settings"));

            var general = ReadLegacyXml(Path.Combine(documentsDirectory, SettingsFileName));
            if (general != null)
                foreach (XmlElement setting in general.SelectNodes("/Settings/*"))
                    SetValue(settings, setting.Name, setting.InnerText);

            var launcher = ReadLegacyXml(Path.Combine(documentsDirectory, "iracing-application-version-manager.settings"));
            var launcherPath = launcher == null ? null : launcher.SelectSingleNode("/Settings/MainExecPath");
            if (launcherPath != null)
                SetValue(settings, "MainExecPath", launcherPath.InnerText);

            if (Directory.Exists(settingsDirectory))
            {
                var oldFiles = Directory.EnumerateDirectories(settingsDirectory, "iRacingReplayDirector.exe_*")
                    .SelectMany(directory => Directory.EnumerateDirectories(directory))
                    .Select(directory => new FileInfo(Path.Combine(directory, "user.config")))
                    .Where(file => file.Exists)
                    .OrderByDescending(file => file.LastWriteTimeUtc)
                    .ThenByDescending(file => file.FullName, StringComparer.OrdinalIgnoreCase);
                foreach (var file in oldFiles)
                {
                    var legacy = ReadLegacyXml(file.FullName);
                    if (legacy == null)
                        continue;

                    var entries = legacy.SelectNodes("/configuration/userSettings/iRacingReplayDirector.Settings/setting | " +
                        "/configuration/userSettings/iRacingReplayDirector.Properties.Settings/setting");
                    foreach (XmlElement entry in entries)
                    {
                        var name = entry.GetAttribute("name");
                        var value = entry["value"];
                        if (name.Length > 0 && value != null && settings.DocumentElement[name] == null)
                            SetValue(settings, name, value.InnerText);
                    }
                }
            }
            return settings;
        }

        private static XmlDocument ReadXml(string path)
        {
            var document = new XmlDocument { XmlResolver = null };
            document.Load(path);
            return document;
        }

        private static XmlDocument ReadLegacyXml(string path)
        {
            if (!File.Exists(path))
                return null;

            try
            {
                return ReadXml(path);
            }
            catch (XmlException)
            {
                Trace.TraceWarning("Invalid legacy settings XML in {0}", path);
                return null;
            }
        }

        private static void SetValue(XmlDocument settings, string name, string value)
        {
            var node = settings.DocumentElement[name];
            if (node == null)
            {
                node = settings.CreateElement(name);
                settings.DocumentElement.AppendChild(node);
            }
            node.InnerText = value;
        }

        private static void SaveSettings(XmlDocument settings)
        {
            Directory.CreateDirectory(SettingsDirectory);
            var temporaryPath = Path.Combine(SettingsDirectory, Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                settings.Save(temporaryPath);
                if (File.Exists(SettingsPath))
                    File.Replace(temporaryPath, SettingsPath, null);
                else
                    File.Move(temporaryPath, SettingsPath);
            }
            finally
            {
                File.Delete(temporaryPath);
            }
        }

        private static void WithSettingsLock(Action action)
        {
            using (var identity = WindowsIdentity.GetCurrent())
            using (var mutex = new Mutex(false, @"Global\iRacingReplayDirector.Settings." + identity.User.Value))
            {
                try
                {
                    mutex.WaitOne();
                }
                catch (AbandonedMutexException)
                {
                    // The lock is acquired even when the previous process exited during a write.
                }

                try
                {
                    action();
                }
                finally
                {
                    mutex.ReleaseMutex();
                }
            }
        }
    }
}
