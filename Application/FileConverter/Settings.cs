// <copyright file="Settings.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter
{
    using System.Linq;
    using System.Xml.Serialization;
    using System.Collections.ObjectModel;
    using System.Globalization;

    using CommunityToolkit.Mvvm.ComponentModel;

    [XmlRoot]
    [XmlType]
    public class Settings : ObservableObject, IXmlSerializable
    {
        public const int Version = 5;

        private bool exitApplicationWhenConversionsFinished = false;
        private float durationBetweenEndOfConversionsAndApplicationExit = 3f;
        private ObservableCollection<ConversionPreset> conversionPresets = new ObservableCollection<ConversionPreset>();
        private bool checkUpgradeAtStartup = true;
        private CultureInfo applicationLanguage;
        private ApplicationTheme theme = ApplicationTheme.System;
        private int maximumNumberOfSimultaneousConversions;
        private bool copyFilesInClipboardAfterConversion = false;
        private bool copyStreamsWhenPossible = true;
        private Helpers.HardwareAccelerationMode hardwareAccelerationMode = Helpers.HardwareAccelerationMode.Off;

        public ConversionPreset GetPresetFromName(string presetName)
        {
            return this.conversionPresets.FirstOrDefault(match => match.FullName == presetName);
        }

        public void Clean()
        {
            for (int index = 0; index < this.ConversionPresets.Count; index++)
            {
                this.ConversionPresets[index].Clean();
            }
        }
        
        /// <summary>
        /// The default presets modified by the user become normal presets, otherwise they would be replaced by the next upgrade.
        /// </summary>
        public void DetectModifiedPresets(Settings defaultSettings)
        {
            // The default presets of the versions before 2.2 are not modified ones: they have to be replaced by the new ones. Ignore them in the
            // settings of the other versions, where the same content comes from the user. Avif is only supported since the version 2.2.
            bool comesFromOldVersion = !this.ModifiedPresetsDetected &&
                                       !this.conversionPresets.Any(preset => preset.OutputType == OutputType.Avif || preset.InputTypes.Contains("avif"));
            XmlHelpers.LoadFromResource<Settings>("Settings", "Settings.previous.xml", out Settings previousSettings);

            this.Clean();
            defaultSettings.Clean();
            previousSettings.Clean();
            foreach (ConversionPreset preset in this.conversionPresets)
            {
                if (preset.IsDefaultSettings && !defaultSettings.conversionPresets.Any(preset.HasSameContent) &&
                    !(comesFromOldVersion && previousSettings.conversionPresets.Any(preset.HasSameContent)))
                {
                    preset.IsDefaultSettings = false;
                }
            }

            this.ModifiedPresetsDetected = true;
        }

        /// <summary>
        /// Same for the presets modified since the last save. The default presets of the saved file can be older than the current ones, when the
        /// application has been upgraded from another Windows account.
        /// </summary>
        public void DetectModifiedPresetsSinceLastSave(Settings savedSettings, Settings defaultSettings)
        {
            if (!savedSettings.ModifiedPresetsDetected)
            {
                savedSettings.DetectModifiedPresets(defaultSettings);
            }

            this.Clean();
            defaultSettings.Clean();
            savedSettings.Clean();
            foreach (ConversionPreset preset in this.conversionPresets)
            {
                if (preset.IsDefaultSettings &&
                    !defaultSettings.conversionPresets.Any(preset.HasSameContent) &&
                    !savedSettings.conversionPresets.Any(saved => saved.IsDefaultSettings && preset.HasSameContent(saved)))
                {
                    preset.IsDefaultSettings = false;
                }
            }

            this.ModifiedPresetsDetected = true;
        }

        public Settings Merge(Settings settings)
        {
            if (settings == null || settings.conversionPresets == null)
            {
                return this;
            }
            
            for (int index = 0; index < settings.conversionPresets.Count; index++)
            {
                ConversionPreset conversionPreset = settings.conversionPresets[index];
                if (this.conversionPresets.Any(match => match.FullName == conversionPreset.FullName))
                {
                    continue;
                }

                this.conversionPresets.Add(conversionPreset);
            }

            return this;
        }

        [XmlAttribute]
        public int SerializationVersion
        {
            get;
            set;
        } = Version;

        // False when the settings come from a version that didn't clear IsDefaultSettings on the presets modified by the user.
        [XmlAttribute]
        public bool ModifiedPresetsDetected
        {
            get;
            set;
        }

        [XmlIgnore]
        public CultureInfo ApplicationLanguage
        {
            get
            {
                return this.applicationLanguage;
            }

            set
            {
                if (this.applicationLanguage != null && this.applicationLanguage.Equals(value))
                {
                    return;
                }

                this.applicationLanguage = value;
                if (this.applicationLanguage != null)
                {
                    System.Threading.Thread.CurrentThread.CurrentCulture = this.applicationLanguage;
                    System.Threading.Thread.CurrentThread.CurrentUICulture = this.applicationLanguage;
                }

                this.OnPropertyChanged();
            }
        }

        [XmlElement]
        public string ApplicationLanguageName
        {
            get
            {
                if (this.ApplicationLanguage == null)
                {
                    return string.Empty;
                }

                return this.ApplicationLanguage.Name;
            }

            set
            {
                if (string.IsNullOrEmpty(value))
                {
                    this.ApplicationLanguage = null;
                    return;
                }

                this.ApplicationLanguage = CultureInfo.GetCultureInfo(value);
            }
        }

        [XmlElement]
        public ApplicationTheme Theme
        {
            get
            {
                return this.theme;
            }

            set
            {
                this.theme = value;
                this.OnPropertyChanged();
            }
        }

        [XmlIgnore]
        public ObservableCollection<ConversionPreset> ConversionPresets
        {
            get
            {
                return this.conversionPresets;
            }

            set
            {
                this.conversionPresets = value;
                this.OnPropertyChanged();
            }
        }

        [XmlElement]
        public bool ExitApplicationWhenConversionsFinished
        {
            get
            {
                return this.exitApplicationWhenConversionsFinished;
            }

            set
            {
                this.exitApplicationWhenConversionsFinished = value;
                this.OnPropertyChanged();
            }
        }

        [XmlElement]
        public float DurationBetweenEndOfConversionsAndApplicationExit
        {
            get
            {
                return this.durationBetweenEndOfConversionsAndApplicationExit;
            }

            set
            {
                this.durationBetweenEndOfConversionsAndApplicationExit = value;
                this.OnPropertyChanged();
            }
        }

        [XmlElement]
        public int MaximumNumberOfSimultaneousConversions
        {
            get
            {
                return this.maximumNumberOfSimultaneousConversions;
            }

            set
            {
                this.maximumNumberOfSimultaneousConversions = value;
                this.OnPropertyChanged();
            }
        }

        [XmlElement("ConversionPreset")]
        public ConversionPreset[] SerializableConversionPresets
        {
            get
            {
                return this.ConversionPresets.ToArray();
            }

            set
            {
                for (int index = 0; index < value.Length; index++)
                {
                    this.ConversionPresets.Add(value[index]);
                }
            }
        }

        [XmlElement]
        public bool CheckUpgradeAtStartup
        {
            get
            {
                return this.checkUpgradeAtStartup;
            }

            set
            {
                this.checkUpgradeAtStartup = value;
                this.OnPropertyChanged();
            }
        }

        [XmlElement]
        public bool CopyFilesInClipboardAfterConversion
        {
            get
            {
                return this.copyFilesInClipboardAfterConversion;
            }

            set
            {
                this.copyFilesInClipboardAfterConversion = value;
                this.OnPropertyChanged();
            }
        }

        [XmlElement]
        public bool CopyStreamsWhenPossible
        {
            get
            {
                return this.copyStreamsWhenPossible;
            }

            set
            {
                this.copyStreamsWhenPossible = value;
                this.OnPropertyChanged();
            }
        }

        [XmlElement]
        public Helpers.HardwareAccelerationMode HardwareAccelerationMode
        {
            get
            {
                return this.hardwareAccelerationMode;
            }

            set
            {
                this.hardwareAccelerationMode = value;
                this.OnPropertyChanged();
            }
        }
        public void OnDeserializationComplete()
        {
            this.DurationBetweenEndOfConversionsAndApplicationExit = System.Math.Max(0, System.Math.Min(10, this.DurationBetweenEndOfConversionsAndApplicationExit));

            for (int index = 0; index < this.ConversionPresets.Count; index++)
            {
                this.ConversionPresets[index].OnDeserializationComplete();
            }

            // Initialize application if it was not deserialized from the settings.
            if (this.ApplicationLanguage == null)
            {
                CultureInfo bestCandidate = null;
                CultureInfo currentUICulture = System.Threading.Thread.CurrentThread.CurrentUICulture;
                foreach (CultureInfo culture in Helpers.GetSupportedCultures())
                {
                    if (culture.Equals(currentUICulture))
                    {
                        bestCandidate = culture;
                        break;
                    }
                    else if (culture.Equals(currentUICulture.Parent))
                    {
                        bestCandidate = culture;
                    }
                }

                if (bestCandidate != null)
                {
                    this.ApplicationLanguage = bestCandidate;
                }
                else
                {
                    Diagnostics.Debug.Log($"Can't find supported culture info for culture {currentUICulture}. Fallback to default culture.");
                    this.ApplicationLanguage = CultureInfo.GetCultureInfo("en");
                }
            }
        }
    }
}
