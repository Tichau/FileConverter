// <copyright file="SettingsService.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

using FileConverter.Properties;

namespace FileConverter.Services
{
    using System;
    using System.Diagnostics;
    using System.IO;

    using CommunityToolkit.Mvvm.ComponentModel;

    using Debug = FileConverter.Diagnostics.Debug;

    public partial class SettingsService : ObservableObject, ISettingsService
    {
        private readonly Func<string, bool> confirm;

        /// <param name="confirm">Ask a question to the user.</param>
        public SettingsService(Func<string, bool> confirm)
        {
            this.confirm = confirm;

            // Load settigns.
            Debug.Log("Load settings...");
            this.Settings = this.Load();
        }

        public Settings Settings
        {
            get;
            private set;
        }
        
        private string UserSettingsTemporaryFilePath
        {
            get
            {
                string path = UserData.Folder;
                path = Path.Combine(path, "Settings.temp.xml");
                return path;
            }
        }

        public bool PostInstallationInitialization()
        {
            Debug.Log("Execute post installation initialization.");

            Settings defaultSettings = null;

            // Load the default settings.
            if (File.Exists(UserData.DefaultSettingsPath))
            {
                try
                {
                    XmlHelpers.LoadFromFile<Settings>("Settings", UserData.DefaultSettingsPath, out defaultSettings);
                }
                catch (Exception exception)
                {
                    Debug.LogError($"Fail to load file converter default settings. {exception.Message}");
                    return false;
                }
            }
            else
            {
                Debug.LogError($"Default settings not found at path {UserData.DefaultSettingsPath}. You should try to reinstall the application.");
                return false;
            }

            // Load user settings if exists.
            Settings userSettings = null;
            if (File.Exists(UserData.SettingsPath))
            {
                try
                {
                    XmlHelpers.LoadFromFile<Settings>("Settings", UserData.SettingsPath, out userSettings);
                }
                catch (Exception)
                {
                    SetAsideUnreadableSettings();
                }

                if (userSettings != null)
                {
                    if (userSettings.SerializationVersion != Settings.Version)
                    {
                        this.MigrateSettingsToCurrentVersion(userSettings);

                        Debug.Log($"File converter settings have been imported from version {userSettings.SerializationVersion} to version {Settings.Version}.");
                        userSettings.SerializationVersion = Settings.Version;
                    }

                    // The presets modified with this version have been detected when they were saved.
                    if (!userSettings.ModifiedPresetsDetected)
                    {
                        userSettings.DetectModifiedPresets(defaultSettings);
                    }

                    // Remove default settings.
                    if (userSettings.ConversionPresets != null)
                    {
                        for (int index = userSettings.ConversionPresets.Count - 1; index >= 0; index--)
                        {
                            if (userSettings.ConversionPresets[index].IsDefaultSettings)
                            {
                                userSettings.ConversionPresets.RemoveAt(index);
                            }
                        }
                    }
                }
            }

            Settings settings = userSettings != null ? userSettings.Merge(defaultSettings) : defaultSettings;
            settings.ModifiedPresetsDetected = true;
            return this.Save(settings);
        }

        public bool SaveSettings()
        {
            try
            {
                XmlHelpers.LoadFromFile<Settings>("Settings", UserData.DefaultSettingsPath, out Settings defaultSettings);

                Settings savedSettings = defaultSettings;
                if (File.Exists(UserData.SettingsPath))
                {
                    XmlHelpers.LoadFromFile<Settings>("Settings", UserData.SettingsPath, out savedSettings);
                    if (savedSettings.SerializationVersion != Settings.Version)
                    {
                        this.MigrateSettingsToCurrentVersion(savedSettings);
                    }
                }

                this.Settings.DetectModifiedPresetsSinceLastSave(savedSettings, defaultSettings);
            }
            catch (Exception exception)
            {
                // Not displayed: the settings can be saved anyway. The next upgrade will detect them.
                this.Settings.ModifiedPresetsDetected = false;
                Debug.Log($"Can't detect the modified presets. {exception.Message}");
            }

            // Loading the previous settings has activated their language.
            if (this.Settings.ApplicationLanguage != null)
            {
                Languages.Activate(this.Settings.ApplicationLanguage);
            }

            return this.Save(this.Settings);
        }

        public void RevertSettings()
        {
            // Load previous preset in order to cancel changes.
            this.Settings = this.Load();
        }

        /// <summary>
        /// They are replaced by the default ones, but the user could want to repair them.
        /// </summary>
        private static void SetAsideUnreadableSettings() => File.Move(UserData.SettingsPath, UserData.SettingsPath + ".bak", true);

        private Settings Load()
        {
            Settings settings = null;
            if (File.Exists(UserData.SettingsPath))
            {
                Settings userSettings = null;
                try
                {
                    var stopwatch = new Stopwatch();
                    stopwatch.Start();
                    XmlHelpers.LoadFromFile<Settings>("Settings", UserData.SettingsPath, out userSettings);
                    stopwatch.Stop();
                    Debug.Log($"Settings load time: {stopwatch.Elapsed.TotalMilliseconds}ms");

                    settings = userSettings;
                }
                catch (Exception)
                {
                    if (!this.confirm(Resources.ErrorCantLoadSettings))
                    {
                        return null;
                    }

                    SetAsideUnreadableSettings();
                    return this.Load();
                }

                if (userSettings != null && userSettings.SerializationVersion != Settings.Version)
                {
                    this.MigrateSettingsToCurrentVersion(userSettings);

                    Debug.Log($"File converter settings has been imported from version {userSettings.SerializationVersion} to version {Settings.Version}.");

                    // Don't save the file now: several instances of the application can be started at the same time. It is saved by the
                    // installer or when the settings are modified.
                    userSettings.SerializationVersion = Settings.Version;
                }
            }
            else
            {
                // Load the default settings.
                if (File.Exists(UserData.DefaultSettingsPath))
                {
                    try
                    {
                        XmlHelpers.LoadFromFile<Settings>("Settings", UserData.DefaultSettingsPath, out Settings defaultSettings);
                        settings = defaultSettings;
                    }
                    catch (Exception exception)
                    {
                        Debug.LogError($"Fail to load file converter default settings. {exception.Message}");
                    }
                }
                else
                {
                    Debug.LogError($"Default settings not found at path {UserData.DefaultSettingsPath}. You should try to reinstall the application.");
                }
            }

            return settings;
        }

        private bool Save(Settings settings)
        {
            if (settings == null)
            {
                throw new ArgumentNullException(nameof(settings));
            }

            settings.Clean();

            try
            {
                // Save the settings in a temporary file, to keep the previous settings if it fails.
                XmlHelpers.SaveToFile("Settings", this.UserSettingsTemporaryFilePath, settings);

                // Copy temporary settings file to the real settings file.
                File.Copy(this.UserSettingsTemporaryFilePath, UserData.SettingsPath, true);
            }
            catch (Exception exception)
            {
                Debug.LogError($"Fail to save the settings. {exception.Message}");
                return false;
            }

            try
            {
                File.Delete(this.UserSettingsTemporaryFilePath);
            }
            catch (Exception exception)
            {
                // The settings are saved. The next save will replace this file.
                Debug.Log($"Can't delete the temporary settings file. {exception.Message}");
            }

            return true;
        }
    }
}
