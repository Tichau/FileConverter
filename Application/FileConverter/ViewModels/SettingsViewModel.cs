// <copyright file="SettingsViewModel.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.ViewModels
{
    using System;
    using System.IO;
    using System.Collections.Generic;
    using System.ComponentModel;
    using System.Diagnostics;
    using System.Globalization;
    using System.Linq;
    using System.Windows;
    using System.Windows.Data;
    using System.Windows.Input;
    using System.Xml;

    using Microsoft.Win32;
    
    using CommunityToolkit.Mvvm.ComponentModel;
    using CommunityToolkit.Mvvm.DependencyInjection;
    using CommunityToolkit.Mvvm.Input;

    using FileConverter.Annotations;
    using FileConverter.Services;
    using FileConverter.Views;

    /// <summary>
    /// This class contains properties that the settings View can data bind to.
    /// </summary>
    public class SettingsViewModel : ObservableRecipient, IDataErrorInfo
    {
        private InputExtensionCategory[] inputCategories;
        private PresetFolderNode presetsRootFolder;
        private PresetFolderNode selectedFolder;
        private PresetNode selectedPreset;
        private Settings settings;
        private bool displaySeeChangeLogLink = true;

        private RelayCommand<string> openUrlCommand;
        private RelayCommand getChangeLogContentCommand;
        private RelayCommand createFolderCommand;
        private RelayCommand newPresetCommand;
        private RelayCommand duplicatePresetCommand;
        private RelayCommand importPresetCommand;
        private RelayCommand exportPresetCommand;
        private RelayCommand exportAllPresetsCommand;
        private RelayCommand removePresetCommand;
        private RelayCommand saveCommand;
        private RelayCommand<CancelEventArgs> closeCommand;

        private ListCollectionView outputTypes;
        private CultureInfo[] supportedCultures;
        private Helpers.HardwareAccelerationMode[] hardwareAccelerationModes = { Helpers.HardwareAccelerationMode.Off, Helpers.HardwareAccelerationMode.CUDA, Helpers.HardwareAccelerationMode.AMF };

        public event Action OnPresetCreated;
        public event Action OnFolderCreated;

        /// <summary>
        /// Initializes a new instance of the SettingsViewModel class.
        /// </summary>
        public SettingsViewModel()
        {
            this.getChangeLogContentCommand = new RelayCommand(this.DownloadChangeLogAction);
            this.openUrlCommand = new RelayCommand<string>((url) => Process.Start(url));
            this.createFolderCommand = new RelayCommand(this.CreateFolder);
            this.newPresetCommand = new RelayCommand(() => this.AddNewPreset(false));
            this.duplicatePresetCommand = new RelayCommand(() => this.AddNewPreset(true), this.CanDuplicateSelectedPreset);
            this.importPresetCommand = new RelayCommand(this.ImportPreset);
            this.exportPresetCommand = new RelayCommand(this.ExportSelectedPreset, this.CanExportSelectedPreset);
            this.exportAllPresetsCommand = new RelayCommand(this.ExportAllPresets, this.CanExportAllPresets);
            this.removePresetCommand = new RelayCommand(this.RemoveSelectedPreset, this.CanRemoveSelectedPreset);
            this.saveCommand = new RelayCommand(this.SaveSettings, this.CanSaveSettings);
            this.closeCommand = new RelayCommand<CancelEventArgs>(this.CloseSettings);

            ISettingsService settingsService = Ioc.Default.GetRequiredService<ISettingsService>();
            this.Settings = settingsService.Settings;

            List<OutputTypeViewModel> outputTypeViewModels = new List<OutputTypeViewModel>();
            outputTypeViewModels.Add(new OutputTypeViewModel(OutputType.Ogg));
            outputTypeViewModels.Add(new OutputTypeViewModel(OutputType.Mp3));
            outputTypeViewModels.Add(new OutputTypeViewModel(OutputType.Aac));
            outputTypeViewModels.Add(new OutputTypeViewModel(OutputType.Flac));
            outputTypeViewModels.Add(new OutputTypeViewModel(OutputType.Wav));
            outputTypeViewModels.Add(new OutputTypeViewModel(OutputType.Mkv));
            outputTypeViewModels.Add(new OutputTypeViewModel(OutputType.Mp4));
            outputTypeViewModels.Add(new OutputTypeViewModel(OutputType.Ogv));
            outputTypeViewModels.Add(new OutputTypeViewModel(OutputType.Webm));
            outputTypeViewModels.Add(new OutputTypeViewModel(OutputType.Avi));
            outputTypeViewModels.Add(new OutputTypeViewModel(OutputType.Png));
            outputTypeViewModels.Add(new OutputTypeViewModel(OutputType.Jpg));
            outputTypeViewModels.Add(new OutputTypeViewModel(OutputType.Webp));
            outputTypeViewModels.Add(new OutputTypeViewModel(OutputType.Ico));
            outputTypeViewModels.Add(new OutputTypeViewModel(OutputType.Gif));
            outputTypeViewModels.Add(new OutputTypeViewModel(OutputType.Pdf));
            this.outputTypes = new ListCollectionView(outputTypeViewModels);
            this.outputTypes.GroupDescriptions.Add(new PropertyGroupDescription("Category"));

            this.SupportedCultures = Helpers.GetSupportedCultures().ToArray();

            this.InitializeCompatibleInputExtensions();
            this.InitializePresetFolders();
        }

        public IEnumerable<InputExtensionCategory> InputCategories
        {
            get
            {
                if (this.inputCategories == null)
                {
                    yield break;
                }

                for (int index = 0; index < this.inputCategories.Length; index++)
                {
                    InputExtensionCategory category = this.inputCategories[index];
                    if (this.SelectedPreset == null || Helpers.IsOutputTypeCompatibleWithCategory(this.SelectedPreset.Preset.OutputType, category.Name))
                    {
                        yield return category;
                    }
                }
            }
        }
        
        public InputPostConversionAction[] InputPostConversionActions => new[]
                                                                             {
                                                                                 InputPostConversionAction.None,
                                                                                 InputPostConversionAction.MoveInArchiveFolder,
                                                                                 InputPostConversionAction.Delete,
                                                                             };

        public PresetFolderNode PresetsRootFolder
        {
            get => this.presetsRootFolder;

            set
            {
                this.presetsRootFolder = value;
                this.OnPropertyChanged();
            }
        }

        public AbstractTreeNode SelectedItem
        {
            get
            {
                if (this.SelectedFolder != null)
                {
                    return this.SelectedFolder;
                }

                return this.SelectedPreset;
            }

            set
            {
                if (value is PresetNode preset)
                {
                    this.SelectedPreset = preset;
                    this.SelectedFolder = null;
                }
                else if (value is PresetFolderNode folder)
                {
                    this.SelectedFolder = folder;
                    this.SelectedPreset = null;
                }
                else
                {
                    this.SelectedPreset = null;
                    this.SelectedFolder = null;
                }

                this.OnPropertyChanged();
            }
        }

        public PresetFolderNode SelectedFolder
        {
            get => this.selectedFolder;

            set
            {
                this.selectedFolder = value;

                this.OnPropertyChanged();
                this.OnPropertyChanged(nameof(this.SelectedItem));
                this.removePresetCommand?.NotifyCanExecuteChanged();
                this.exportPresetCommand?.NotifyCanExecuteChanged();
                this.duplicatePresetCommand?.NotifyCanExecuteChanged();
            }
        }

        public PresetNode SelectedPreset
        {
            get => this.selectedPreset;

            set
            {
                if (this.selectedPreset != null)
                {
                    this.selectedPreset.Preset.PropertyChanged -= this.SelectedPresetPropertyChanged;
                }

                this.selectedPreset = value;

                if (this.selectedPreset != null)
                {
                    this.selectedPreset.Preset.PropertyChanged += this.SelectedPresetPropertyChanged;
                }

                this.OnPropertyChanged();
                this.OnPropertyChanged(nameof(this.SelectedItem));
                this.OnPropertyChanged(nameof(this.InputCategories));
                this.removePresetCommand?.NotifyCanExecuteChanged();
                this.exportPresetCommand?.NotifyCanExecuteChanged();
                this.duplicatePresetCommand?.NotifyCanExecuteChanged();
            }
        }

        public Settings Settings
        {
            get => this.settings;

            set
            {
                this.settings = value;
                this.OnPropertyChanged();
            }
        }

        public CultureInfo[] SupportedCultures
        {
            get => this.supportedCultures;
            set
            {
                this.supportedCultures = value;
                this.OnPropertyChanged();
            }
        }

        public Helpers.HardwareAccelerationMode[] HardwareAccelerationModes
        {
            get => this.hardwareAccelerationModes;
            set
            {
                this.hardwareAccelerationModes = value;
                this.OnPropertyChanged();
            }
        }

        public ListCollectionView OutputTypes
        {
            get => this.outputTypes;
            set
            {
                this.outputTypes = value;
                this.OnPropertyChanged();
            }
        }
        
        public bool DisplaySeeChangeLogLink
        {
            get
            {
                return this.displaySeeChangeLogLink;
            }

            private set
            {
                this.displaySeeChangeLogLink = value;

                this.OnPropertyChanged();
            }
        }
        
        public ICommand GetChangeLogContentCommand => this.getChangeLogContentCommand;

        public ICommand OpenUrlCommand => this.openUrlCommand;

        public ICommand CreateFolderCommand => this.createFolderCommand;

        public ICommand AddNewPresetCommand => this.newPresetCommand;

        public ICommand DuplicatePresetCommand => this.duplicatePresetCommand;

        public ICommand ImportPresetCommand => this.importPresetCommand;

        public ICommand ExportPresetCommand => this.exportPresetCommand;

        public ICommand ExportAllPresetsCommand => this.exportAllPresetsCommand;

        public ICommand RemoveSelectedPresetCommand => this.removePresetCommand;

        public ICommand SaveCommand => this.saveCommand;

        public ICommand CloseCommand => this.closeCommand;

        public TreeViewSelectionBehavior.IsChildOfPredicate PresetsHierarchyPredicate => (object nodeA, object nodeB) =>
            {
                if (nodeA is PresetNode)
                {
                    return false;
                }

                PresetFolderNode parentFolder = nodeA as PresetFolderNode;
                Diagnostics.Debug.Assert(parentFolder != null, "Node should be a preset folder.");

                return parentFolder.IsNodeInHierarchy(nodeB as AbstractTreeNode, true);
            };

        public string Error
        {
            get
            {
                string nodeError = this.CheckErrorRecursively(this.presetsRootFolder);
                if (!string.IsNullOrEmpty(nodeError))
                {
                    return nodeError;
                }

                return string.Empty;
            }
        }

        public string this[string columnName] => this.Error;

        [NotNull]
        public string ImportDirectoryPath
        {
            get
            {
                string path = FileConverter.Registry.GetValue(FileConverter.Registry.Keys.ImportInitialFolder, Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
                if (!Directory.Exists(path))
                {
                    path = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                }

                return path;
            }

            set
            {
                if (!Directory.Exists(value))
                {
                    return;
                }

                FileConverter.Registry.SetValue(FileConverter.Registry.Keys.ImportInitialFolder, value);
            }
        }

        private string CheckErrorRecursively(AbstractTreeNode node)
        {
            string nodeError = node.Error;
            if (!string.IsNullOrEmpty(nodeError))
            {
                return nodeError;
            }

            if (node is PresetFolderNode folder)
            {
                foreach (AbstractTreeNode child in folder.Children)
                {
                    nodeError = this.CheckErrorRecursively(child);
                    if (!string.IsNullOrEmpty(nodeError))
                    {
                        return nodeError;
                    }
                }
            }

            return string.Empty;
        }

        private void SelectedPresetPropertyChanged(object sender, PropertyChangedEventArgs eventArgs)
        {
            if (eventArgs.PropertyName == "OutputType")
            {
                this.OnPropertyChanged(nameof(this.InputCategories));
            }

            this.saveCommand.NotifyCanExecuteChanged();
        }

        private void NodePropertyChanged(object sender, PropertyChangedEventArgs eventArgs)
        {
            this.saveCommand.NotifyCanExecuteChanged();
        }

        private void DownloadChangeLogAction()
        {
            IUpgradeService upgradeService = Ioc.Default.GetRequiredService<IUpgradeService>();
            upgradeService.DownloadChangeLog();
            this.DisplaySeeChangeLogLink = false;
        }

        private void InitializeCompatibleInputExtensions()
        {
            List<InputExtensionCategory> categories = new List<InputExtensionCategory>();
            for (int index = 0; index < Helpers.CompatibleInputExtensions.Length; index++)
            {
                string compatibleInputExtension = Helpers.CompatibleInputExtensions[index];
                string extensionCategory = Helpers.GetExtensionCategory(compatibleInputExtension);
                InputExtensionCategory category = categories.Find(match => match.Name == extensionCategory);
                if (category == null)
                {
                    category = new InputExtensionCategory(extensionCategory);
                    categories.Add(category);
                }

                category.AddExtension(compatibleInputExtension);
            }

            this.inputCategories = categories.ToArray();
            this.OnPropertyChanged(nameof(this.InputCategories));
        }

        private void InitializePresetFolders()
        {
            this.presetsRootFolder = new PresetFolderNode(null, null);
            foreach (ConversionPreset preset in this.Settings.ConversionPresets)
            {
                PresetFolderNode parent = this.presetsRootFolder;
                foreach (string folderName in preset.ParentFoldersNames)
                {
                    PresetFolderNode subFolder = parent.Children.FirstOrDefault(match => match is PresetFolderNode && ((PresetFolderNode)match).Name == folderName) as PresetFolderNode;
                    if (subFolder == null)
                    {
                        subFolder = this.CreateFolderNode(folderName, parent);
                    }

                    parent = subFolder;
                }

                this.CreatePresetNode(preset, parent);
            }

            this.OnPropertyChanged(nameof(this.PresetsRootFolder));
        }

        private void ComputePresetsParentFoldersNamesAndFillSettings(AbstractTreeNode node, List<string> folderNamesCache)
        {
            if (node is PresetFolderNode folder)
            {
                if (!string.IsNullOrEmpty(folder.Name))
                {
                    folderNamesCache.Add(folder.Name);
                }

                foreach (var child in folder.Children)
                {
                    this.ComputePresetsParentFoldersNamesAndFillSettings(child, folderNamesCache);
                }

                if (!string.IsNullOrEmpty(folder.Name))
                {
                    folderNamesCache.RemoveAt(folderNamesCache.Count - 1);
                }
            }
            else if (node is PresetNode preset)
            {
                preset.Preset.ParentFoldersNames = folderNamesCache.ToArray();
                this.settings.ConversionPresets.Add(preset.Preset);
            }
        }

        private void CloseSettings(CancelEventArgs args)
        {
            ISettingsService settingsService = Ioc.Default.GetRequiredService<ISettingsService>();
            settingsService.RevertSettings();
            this.Settings = settingsService.Settings;
            if (this.presetsRootFolder != null)
            {
                this.UnbindNode(this.presetsRootFolder);
            }

            this.InitializePresetFolders();
            this.SelectedItem = null;
            this.NotifyPresetTreeCommandsCanExecuteChanged();

            INavigationService navigationService = Ioc.Default.GetRequiredService<INavigationService>();
            navigationService.Close(Pages.Settings, args != null);
        }

        private bool CanSaveSettings()
        {
            return string.IsNullOrEmpty(this.Error);
        }

        private void SaveSettings()
        {
            // Compute parent folder names.
            this.settings.ConversionPresets.Clear();
            this.ComputePresetsParentFoldersNamesAndFillSettings(this.presetsRootFolder, new List<string>());
            
            // Save changes.
            ISettingsService settingsService = Ioc.Default.GetRequiredService<ISettingsService>();
            settingsService.SaveSettings();

            INavigationService navigationService = Ioc.Default.GetRequiredService<INavigationService>();
            navigationService.Close(Pages.Settings, false);
        }

        private void CreateFolder()
        {
            PresetFolderNode parent;
            if (this.SelectedFolder != null)
            {
                parent = this.SelectedFolder;
            }
            else if (this.SelectedItem != null)
            {
                parent = this.SelectedItem.Parent;
            }
            else
            {
                parent = this.presetsRootFolder;
            }

            int insertIndex = parent.Children.IndexOf(this.SelectedItem) + 1;
            if (insertIndex < 0)
            {
                insertIndex = parent.Children.Count;
            }

            // Generate a unique folder name.
            string folderName = Properties.Resources.DefaultFolderName;
            int index = 1;
            while (parent.Children.Any(match => match is PresetFolderNode folder && folder.Name == folderName))
            {
                index++;
                folderName = $"{Properties.Resources.DefaultFolderName} ({index})";
            }

            PresetFolderNode newFolder = new PresetFolderNode(folderName, parent);

            parent.Children.Insert(insertIndex, newFolder);

            newFolder.PropertyChanged += this.NodePropertyChanged;

            this.SelectedItem = newFolder;

            this.NotifyPresetTreeCommandsCanExecuteChanged();

            this.OnFolderCreated?.Invoke();
        }

        private bool CanDuplicateSelectedPreset()
        {
            return this.SelectedPreset != null;
        }

        private void AddNewPreset(bool duplicate)
        {
            PresetFolderNode parent;
            if (this.SelectedFolder != null)
            {
                parent = this.SelectedFolder;
            }
            else if (this.SelectedItem != null)
            {
                parent = this.SelectedItem.Parent;
            }
            else
            {
                parent = this.presetsRootFolder;
            }

            int insertIndex = parent.Children.IndexOf(this.SelectedItem) + 1;
            if (insertIndex < 0)
            {
                insertIndex = parent.Children.Count;
            }

            // Generate a unique preset name.
            string presetName = Properties.Resources.DefaultPresetName;
            int index = 1;
            while (parent.Children.Any(match => match is PresetNode folder && folder.Preset.ShortName == presetName))
            {
                index++;
                presetName = $"{Properties.Resources.DefaultPresetName} ({index})";
            }

            // Create preset by copying the selected one.
            ConversionPreset newPreset = null;
            if (this.SelectedPreset != null && duplicate)
            {
                newPreset = new ConversionPreset(presetName, this.SelectedPreset.Preset);
            }
            else
            {
                newPreset = new ConversionPreset(presetName, OutputType.Mkv, new string[0]);
            }

            PresetNode node = new PresetNode(newPreset, parent);

            parent.Children.Insert(insertIndex, node);

            node.PropertyChanged += this.NodePropertyChanged;

            this.SelectedItem = node;

            this.OnPresetCreated?.Invoke();

            this.NotifyPresetTreeCommandsCanExecuteChanged();
        }

        internal List<ConversionPreset> LoadPresetsFromFile(string filePath)
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
            {
                throw new FileNotFoundException("Preset file does not exist.", filePath);
            }

            string rootElementName = ReadXmlRootElementName(filePath);
            List<ConversionPreset> loadedPresets;

            if (string.Equals(rootElementName, "Presets", StringComparison.Ordinal))
            {
                XmlHelpers.LoadFromFile("Presets", filePath, out loadedPresets);
            }
            else if (string.Equals(rootElementName, "Settings", StringComparison.Ordinal))
            {
                Settings importedSettings;
                XmlHelpers.LoadFromFile("Settings", filePath, out importedSettings);
                loadedPresets = importedSettings?.ConversionPresets != null
                    ? importedSettings.ConversionPresets.ToList()
                    : new List<ConversionPreset>();
            }
            else
            {
                throw new InvalidDataException($"Unexpected XML root element '{rootElementName}'.");
            }

            List<ConversionPreset> normalizedPresets = new List<ConversionPreset>();
            if (loadedPresets == null)
            {
                return normalizedPresets;
            }

            foreach (ConversionPreset preset in loadedPresets)
            {
                if (preset == null || preset.OutputType == OutputType.None || string.IsNullOrWhiteSpace(preset.ShortName))
                {
                    continue;
                }

                if (preset.InputTypes == null)
                {
                    preset.InputTypes = new List<string>();
                }

                if (string.IsNullOrEmpty(preset.OutputFileNameTemplate))
                {
                    preset.OutputFileNameTemplate = "(p)(f)";
                }

                preset.ParentFoldersNames = preset.ParentFoldersNames != null
                    ? preset.ParentFoldersNames.Where(folderName => !string.IsNullOrWhiteSpace(folderName)).ToArray()
                    : new string[0];

                preset.OnDeserializationComplete();
                normalizedPresets.Add(preset);
            }

            return normalizedPresets;
        }

        internal void ApplyImportedPresets(IEnumerable<ConversionPreset> presetsToImport, bool replaceExisting)
        {
            if (presetsToImport == null)
            {
                return;
            }

            if (replaceExisting && this.presetsRootFolder != null)
            {
                foreach (AbstractTreeNode child in this.presetsRootFolder.Children.ToList())
                {
                    this.UnbindNode(child);
                }

                this.presetsRootFolder.Children.Clear();
                this.SelectedItem = null;
            }

            bool itemSelected = false;
            foreach (ConversionPreset conversionPreset in presetsToImport)
            {
                PresetFolderNode parent = this.PresetsRootFolder;
                if (conversionPreset.ParentFoldersNames != null)
                {
                    foreach (string folderName in conversionPreset.ParentFoldersNames)
                    {
                        if (string.IsNullOrWhiteSpace(folderName))
                        {
                            continue;
                        }

                        PresetFolderNode folderNode = parent.Children.FirstOrDefault(match => match is PresetFolderNode && match.Name == folderName) as PresetFolderNode;
                        if (folderNode == null)
                        {
                            folderNode = this.CreateFolderNode(folderName, parent);

                            if (!itemSelected)
                            {
                                this.SelectedItem = folderNode;
                                itemSelected = true;
                            }
                        }

                        parent = folderNode;
                    }
                }

                string baseName = conversionPreset.ShortName;
                string uniqueName = baseName;
                int suffix = 1;
                while (parent.Children.Any(match => match.Name == uniqueName))
                {
                    suffix++;
                    uniqueName = $"{baseName} ({suffix})";
                }

                conversionPreset.ShortName = uniqueName;
                PresetNode node = this.CreatePresetNode(conversionPreset, parent);
                if (!itemSelected)
                {
                    this.SelectedItem = node;
                    itemSelected = true;
                }
            }

            this.NotifyPresetTreeCommandsCanExecuteChanged();
        }

        internal List<ConversionPreset> CollectAllPresets()
        {
            this.settings.ConversionPresets.Clear();
            this.ComputePresetsParentFoldersNamesAndFillSettings(this.presetsRootFolder, new List<string>());

            List<ConversionPreset> presetsToExport = new List<ConversionPreset>();
            this.FillWithPresetsRecursively(this.presetsRootFolder, presetsToExport);
            return presetsToExport;
        }

        internal void ExportAllPresetsToFile(string filePath)
        {
            List<ConversionPreset> presetsToExport = this.CollectAllPresets();
            XmlHelpers.SaveToFile("Presets", filePath, presetsToExport);
        }

        private static string ReadXmlRootElementName(string filePath)
        {
            XmlReaderSettings readerSettings = new XmlReaderSettings
            {
                IgnoreComments = true,
                IgnoreWhitespace = true,
                DtdProcessing = DtdProcessing.Prohibit,
            };

            using (StreamReader streamReader = new StreamReader(filePath))
            using (XmlReader xmlReader = XmlReader.Create(streamReader, readerSettings))
            {
                xmlReader.MoveToContent();
                return xmlReader.Name;
            }
        }

        private void ImportPreset()
        {
            OpenFileDialog openFileDialog = new OpenFileDialog
            {
                Title = Properties.Resources.ImportPresetsDialogTitle,
                Filter = "Preset file (*.xml)|*.xml",
                InitialDirectory = this.ImportDirectoryPath,
            };

            if (openFileDialog.ShowDialog() != true)
            {
                return;
            }

            if (!File.Exists(openFileDialog.FileName))
            {
                Diagnostics.Debug.LogError("File does not exists.");
                return;
            }

            string directoryPath = Path.GetDirectoryName(openFileDialog.FileName);
            if (!string.IsNullOrEmpty(directoryPath))
            {
                this.ImportDirectoryPath = directoryPath;
            }

            List<ConversionPreset> presetsToImport;
            try
            {
                presetsToImport = this.LoadPresetsFromFile(openFileDialog.FileName);
            }
            catch (Exception exception)
            {
                MessageBox.Show(
                    $"{Properties.Resources.ErrorInvalidPresetFile}\n\n{exception.Message}",
                    Properties.Resources.Error,
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                return;
            }

            if (presetsToImport.Count == 0)
            {
                MessageBox.Show(
                    Properties.Resources.ErrorNoPresetsToImport,
                    Properties.Resources.Error,
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            bool replaceExisting = false;
            if (this.HasAnyPreset(this.presetsRootFolder))
            {
                MessageBoxResult choice = MessageBox.Show(
                    Properties.Resources.ImportPresetsReplaceOrMergePrompt,
                    Properties.Resources.ImportPresetsDialogTitle,
                    MessageBoxButton.YesNoCancel,
                    MessageBoxImage.Question);

                if (choice == MessageBoxResult.Cancel)
                {
                    return;
                }

                replaceExisting = choice == MessageBoxResult.Yes;
            }

            this.ApplyImportedPresets(presetsToImport, replaceExisting);
        }

        private void ExportSelectedPreset()
        {
            this.settings.ConversionPresets.Clear();
            this.ComputePresetsParentFoldersNamesAndFillSettings(this.presetsRootFolder, new List<string>());

            List<ConversionPreset> presetsToExport = new List<ConversionPreset>();
            this.FillWithPresetsRecursively(this.SelectedItem, presetsToExport);
            if (presetsToExport.Count == 0)
            {
                MessageBox.Show(
                    Properties.Resources.ErrorNoPresetsToExport,
                    Properties.Resources.Error,
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            SaveFileDialog saveFileDialog = new SaveFileDialog
            {
                Title = "Export selected preset or folder",
                Filter = "Preset file (*.xml)|*.xml",
                InitialDirectory = this.ImportDirectoryPath,
            };

            if (saveFileDialog.ShowDialog() == true)
            {
                string filePath = saveFileDialog.FileName;
                string directoryPath = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(directoryPath))
                {
                    this.ImportDirectoryPath = directoryPath;
                }

                if (Path.GetExtension(filePath) != ".xml")
                {
                    filePath += ".xml";
                }

                XmlHelpers.SaveToFile("Presets", filePath, presetsToExport);
            }
        }

        private bool CanExportSelectedPreset()
        {
            return this.SelectedItem != null;
        }

        private void ExportAllPresets()
        {
            List<ConversionPreset> presetsToExport = this.CollectAllPresets();
            if (presetsToExport.Count == 0)
            {
                MessageBox.Show(
                    Properties.Resources.ErrorNoPresetsToExport,
                    Properties.Resources.Error,
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            SaveFileDialog saveFileDialog = new SaveFileDialog
            {
                Title = Properties.Resources.ExportAllPresetsDialogTitle,
                Filter = "Preset file (*.xml)|*.xml",
                FileName = "FileConverterPresets.xml",
                InitialDirectory = this.ImportDirectoryPath,
            };

            if (saveFileDialog.ShowDialog() == true)
            {
                string filePath = saveFileDialog.FileName;
                string directoryPath = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(directoryPath))
                {
                    this.ImportDirectoryPath = directoryPath;
                }

                if (Path.GetExtension(filePath) != ".xml")
                {
                    filePath += ".xml";
                }

                XmlHelpers.SaveToFile("Presets", filePath, presetsToExport);
            }
        }

        private bool CanExportAllPresets()
        {
            return this.presetsRootFolder != null && this.HasAnyPreset(this.presetsRootFolder);
        }

        private bool HasAnyPreset(AbstractTreeNode node)
        {
            if (node is PresetNode)
            {
                return true;
            }

            if (node is PresetFolderNode folder)
            {
                foreach (AbstractTreeNode child in folder.Children)
                {
                    if (this.HasAnyPreset(child))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private void NotifyPresetTreeCommandsCanExecuteChanged()
        {
            this.removePresetCommand?.NotifyCanExecuteChanged();
            this.exportPresetCommand?.NotifyCanExecuteChanged();
            this.exportAllPresetsCommand?.NotifyCanExecuteChanged();
            this.duplicatePresetCommand?.NotifyCanExecuteChanged();
            this.saveCommand?.NotifyCanExecuteChanged();
        }

        private void RemoveSelectedPreset()
        {
            this.SelectedItem.PropertyChanged -= this.NodePropertyChanged;

            this.SelectedItem.Parent.Children.Remove(this.SelectedItem);

            this.SelectedItem = null;

            this.NotifyPresetTreeCommandsCanExecuteChanged();
        }

        private bool CanRemoveSelectedPreset()
        {
            return this.SelectedItem != null;
        }

        protected override void OnDeactivated()
        {
            base.OnDeactivated();

            this.UnbindNode(this.presetsRootFolder);
        }

        private void UnbindNode(AbstractTreeNode node)
        {
            node.PropertyChanged -= this.NodePropertyChanged;

            if (node is PresetFolderNode folder)
            {
                foreach (AbstractTreeNode child in folder.Children)
                {
                    this.UnbindNode(child);
                }
            }
        }

        private void FillWithPresetsRecursively(AbstractTreeNode node, List<ConversionPreset> presets)
        {
            if (node is PresetNode presetNode)
            {
                presets.Add(presetNode.Preset);
            }
            else if (node is PresetFolderNode folder)
            {
                foreach (AbstractTreeNode childNode in folder.Children)
                {
                    this.FillWithPresetsRecursively(childNode, presets);
                }
            }
        }

        private PresetFolderNode CreateFolderNode(string folderName, PresetFolderNode parent)
        {
            PresetFolderNode subFolder = new PresetFolderNode(folderName, parent);
            parent.Children.Add(subFolder);

            subFolder.PropertyChanged += this.NodePropertyChanged;
            return subFolder;
        }

        private PresetNode CreatePresetNode(ConversionPreset preset, PresetFolderNode parent)
        {
            PresetNode presetNode = new PresetNode(preset, parent);
            parent.Children.Add(presetNode);

            presetNode.PropertyChanged += this.NodePropertyChanged;
            return presetNode;
        }
    }
}
