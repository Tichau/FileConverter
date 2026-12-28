// <copyright file="SettingsService.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

using FileConverter.Properties;

namespace FileConverter.Services
{
    using System;
    using System.Diagnostics;
    using System.IO;
    using System.Windows;

    using CommunityToolkit.Mvvm.ComponentModel;

    using Debug = FileConverter.Diagnostics.Debug;

    public partial class SettingsService : ObservableObject, ISettingsService
    {
        public SettingsService()
        {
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
                string path = FileConverterExtension.PathHelpers.GetUserDataFolderPath;
                path = Path.Combine(path, "Settings.temp.xml");
                return path;
            }
        }

        public bool PostInstallationInitialization()
        {
            Debug.Log("Execute post installation initialization.");

            Settings defaultSettings = null;

            // Load the default settings.
            if (File.Exists(FileConverterExtension.PathHelpers.DefaultSettingsFilePath))
            {
                try
                {
                    XmlHelpers.LoadFromFile<Settings>("Settings", FileConverterExtension.PathHelpers.DefaultSettingsFilePath, out defaultSettings);
                }
                catch (Exception exception)
                {
                    Debug.LogError($"Fail to load file converter default settings. {exception.Message}");
                    return false;
                }
            }
            else
            {
                Debug.LogError($"Default settings not found at path {FileConverterExtension.PathHelpers.DefaultSettingsFilePath}. You should try to reinstall the application.");
                return false;
            }

            // Load user settings if exists.
            Settings userSettings = null;
            if (File.Exists(FileConverterExtension.PathHelpers.UserSettingsFilePath))
            {
                try
                {
                    XmlHelpers.LoadFromFile<Settings>("Settings", FileConverterExtension.PathHelpers.UserSettingsFilePath, out userSettings);
                }
                catch (Exception)
                {
                    File.Delete(FileConverterExtension.PathHelpers.UserSettingsFilePath);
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
                XmlHelpers.LoadFromFile<Settings>("Settings", FileConverterExtension.PathHelpers.DefaultSettingsFilePath, out Settings defaultSettings);

                Settings savedSettings = defaultSettings;
                if (File.Exists(FileConverterExtension.PathHelpers.UserSettingsFilePath))
                {
                    XmlHelpers.LoadFromFile<Settings>("Settings", FileConverterExtension.PathHelpers.UserSettingsFilePath, out savedSettings);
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
                System.Threading.Thread.CurrentThread.CurrentCulture = this.Settings.ApplicationLanguage;
                System.Threading.Thread.CurrentThread.CurrentUICulture = this.Settings.ApplicationLanguage;
            }

            return this.Save(this.Settings);
        }

        public void RevertSettings()
        {
            // Load previous preset in order to cancel changes.
            this.Settings = this.Load();
        }

        private Settings Load()
        {
            Settings settings = null;
            if (File.Exists(FileConverterExtension.PathHelpers.UserSettingsFilePath))
            {
                Settings userSettings = null;
                try
                {
                    var stopwatch = new Stopwatch();
                    stopwatch.Start();
                    XmlHelpers.LoadFromFile<Settings>("Settings", FileConverterExtension.PathHelpers.UserSettingsFilePath, out userSettings);
                    stopwatch.Stop();
                    Debug.Log($"Settings load time: {stopwatch.Elapsed.TotalMilliseconds}ms");

                    settings = userSettings;
                }
                catch (Exception)
                {
                    MessageBoxResult messageBoxResult =
                        MessageBox.Show(Resources.ErrorCantLoadSettings,
                            Resources.Error,
                            MessageBoxButton.YesNo,
                            MessageBoxImage.Exclamation);

                    if (messageBoxResult == MessageBoxResult.Yes)
                    {
                        File.Delete(FileConverterExtension.PathHelpers.UserSettingsFilePath);
                        return this.Load();
                    }
                    else if (messageBoxResult == MessageBoxResult.No)
                    {
                        return null;
                    }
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
                if (File.Exists(FileConverterExtension.PathHelpers.DefaultSettingsFilePath))
                {
                    try
                    {
                        XmlHelpers.LoadFromFile<Settings>("Settings", FileConverterExtension.PathHelpers.DefaultSettingsFilePath, out Settings defaultSettings);
                        settings = defaultSettings;
                    }
                    catch (Exception exception)
                    {
                        Debug.LogError($"Fail to load file converter default settings. {exception.Message}");
                    }
                }
                else
                {
                    Debug.LogError($"Default settings not found at path {FileConverterExtension.PathHelpers.DefaultSettingsFilePath}. You should try to reinstall the application.");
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
                FileConverterExtension.XmlHelpers.SaveToFile("Settings", this.UserSettingsTemporaryFilePath, settings);

                // Copy temporary settings file to the real settings file.
                File.Copy(this.UserSettingsTemporaryFilePath, FileConverterExtension.PathHelpers.UserSettingsFilePath, true);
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
