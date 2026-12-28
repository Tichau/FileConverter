// <copyright file="ConversionJob.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.ConversionJobs
{
    using System;
    using System.ComponentModel;
    using System.Runtime.CompilerServices;
    using System.Windows.Input;
    
    using CommunityToolkit.Mvvm.Input;

    using FileConverter.Diagnostics;

    public class ConversionJob : INotifyPropertyChanged
    {
        private float progress = 0f;
        private DateTime startTime;
        private ConversionState state = ConversionState.Unknown;
        private string errorMessage = string.Empty;
        private string userState = string.Empty;
        private RelayCommand cancelCommand;

        private readonly string initialInputPath;
        private int currentOutputFilePathIndex;
        private bool outputFilesExistedBeforeConversion;

        public ConversionJob()
        {
            this.UserState = "Design Mode";

            this.ConversionPreset = null;
            this.initialInputPath = string.Empty;
            this.InputFilePath = @"C:\Path\To\AVery\Long\Location\WithAVeryNiceFile.png";
            this.OutputFilePaths = new[] { "C:\\Path\\To\\AVery\\Long\\Location\\WithAVeryNiceFile.jpg" };
            this.StartTime = DateTime.Now - TimeSpan.FromMinutes(1.2);
            this.State = ConversionState.InProgress;
            this.StateFlags = ConversionFlags.None;
            this.Progress = 0.6f;
        }

        public ConversionJob(ConversionPreset conversionPreset, string inputFilePath)
        {
            if (conversionPreset == null)
            {
                throw new ArgumentNullException(nameof(conversionPreset));
            }

            if (string.IsNullOrEmpty(inputFilePath))
            {
                throw new ArgumentNullException(nameof(inputFilePath));
            }

            this.State = ConversionState.Unknown;
            this.initialInputPath = inputFilePath;
            this.InputFilePath = inputFilePath;
            this.ConversionPreset = conversionPreset;
            this.UserState = Properties.Resources.ConversionStatePrepareConversion;
        }

        public event PropertyChangedEventHandler PropertyChanged;
        
        public ConversionPreset ConversionPreset
        {
            get;
            private set;
        }

        public string InputFilePath
        {
            get;
            set;
        }

        public string OutputFilePath
        {
            get
            {
                if (this.OutputFilePaths == null || this.OutputFilePaths.Length == 0)
                {
                    return string.Empty;
                }

                if (this.CurrentOutputFilePathIndex < 0)
                {
                    return this.OutputFilePaths[0];
                }

                if (this.CurrentOutputFilePathIndex >= this.OutputFilePaths.Length)
                {
                    return this.OutputFilePaths[this.OutputFilePaths.Length - 1];
                }

                return this.OutputFilePaths[this.CurrentOutputFilePathIndex];
            }
        }

        public ConversionState State
        {
            get => this.state;

            private set
            {
                this.state = value;
                this.NotifyPropertyChanged();
                Application.Current?.Dispatcher.BeginInvoke((Action)(() => this.cancelCommand?.NotifyCanExecuteChanged()));
            }
        }

        public string UserState
        {
            get => this.userState;

            protected set
            {
                this.userState = value;
                this.NotifyPropertyChanged();
            }
        }

        public float Progress
        {
            get => this.progress;

            protected set
            {
                this.progress = value;
                this.NotifyPropertyChanged();
            }
        }

        public DateTime StartTime
        {
            get => this.startTime;

            protected set
            {
                this.startTime = value;
                this.NotifyPropertyChanged();
            }
        }

        public string ErrorMessage
        {
            get => this.errorMessage;

            private set
            {
                this.errorMessage = value;
                this.NotifyPropertyChanged();
            }
        }

        public ConversionFlags StateFlags
        {
            get;
            protected set;
        }

        public ICommand CancelCommand
        {
            get
            {
                if (this.cancelCommand == null)
                {
                    this.cancelCommand = new RelayCommand(this.Cancel, this.IsCancelable);
                }

                return this.cancelCommand;
            }
        }

        /// <summary>
        /// Gets a value indicating whether errors have been reported during a conversion that ended successfully.
        /// The input file is never moved or deleted in this case.
        /// </summary>
        public bool HasConversionWarnings
        {
            get;
            protected set;
        }

        protected bool CancelIsRequested
        {
            get;
            private set;
        }

        protected int CurrentOutputFilePathIndex
        {
            get => this.currentOutputFilePathIndex;

            set
            {
                this.currentOutputFilePathIndex = value;
                this.NotifyPropertyChanged(nameof(this.OutputFilePath));
            }
        }

        protected virtual InputPostConversionAction InputPostConversionAction
        {
            get
            {
                if (this.ConversionPreset == null)
                {
                    return InputPostConversionAction.None;
                }

                return this.ConversionPreset.InputPostConversionAction;
            }
        }

        protected virtual bool IsCancelable() => this.State == ConversionState.InProgress;

        protected string[] OutputFilePaths
        {
            get;
            private set;
        }

        public virtual bool CanStartConversion(ConversionFlags conversionFlags)
        {
            return (conversionFlags & ConversionFlags.CdDriveExtraction) == 0;
        }

        public void PrepareConversion(params string[] outputFilePaths)
        {
            try
            {
                this.PrepareConversionInternal(outputFilePaths);
            }
            catch (Exception exception)
            {
                // A job that can't be prepared must not prevent the conversion of the other files.
                Debug.Log(exception.ToString());
                this.ConversionFailed(Properties.Resources.ErrorDuringJobInitialization);
            }

            if (this.State == ConversionState.Failed)
            {
                this.RestoreInputFile();
            }
        }

        private void PrepareConversionInternal(string[] outputFilePaths)
        {
            if (this.ConversionPreset == null)
            {
                throw new Exception("The conversion preset must be valid.");
            }

            this.InputFilePath = this.initialInputPath;

            string extension = System.IO.Path.GetExtension(this.initialInputPath);
            extension = extension.Substring(1, extension.Length - 1);
            string extensionCategory = Helpers.GetExtensionCategory(extension);
            if (!Helpers.IsOutputTypeCompatibleWithCategory(this.ConversionPreset.OutputType, extensionCategory))
            {
                this.ConversionFailed(Properties.Resources.ErrorInputTypeIncompatibleWithOutputType);
                return;
            }

            this.OutputFilePaths = outputFilePaths;
            if (this.OutputFilePaths.Length == 0)
            {
                int outputFilesCount = this.GetOutputFilesCount();
                this.OutputFilePaths = new string[outputFilesCount];
            }

            for (int index = 0; index < this.OutputFilePaths.Length; index++)
            {
                if (!string.IsNullOrEmpty(this.OutputFilePaths[index]))
                {
                    // Don't generate a path if it has already been set.
                    continue;
                }

                string path = this.ConversionPreset.GenerateOutputFilePath(this.initialInputPath, index + 1, this.OutputFilePaths.Length);

                if (!PathHelpers.IsPathValid(path))
                {
                    this.ConversionFailed(Properties.Resources.ErrorInvalidOutputPath);
                    Debug.Log($"Invalid output path generated: {path} from input: {this.InputFilePath}.");
                    return;
                }

                if (string.Equals(path, this.InputFilePath, StringComparison.OrdinalIgnoreCase))
                {
                    // If the input post conversion action is to move or delete the input file, change its name in order to keep the output name intact.
                    if (this.ConversionPreset.InputPostConversionAction == InputPostConversionAction.MoveInArchiveFolder ||
                        this.ConversionPreset.InputPostConversionAction == InputPostConversionAction.Delete)
                    {
                        string inputExtension = System.IO.Path.GetExtension(this.InputFilePath);
                        string pathWithoutExtension = this.InputFilePath.Substring(0, this.InputFilePath.Length - inputExtension.Length);
                        this.InputFilePath = PathHelpers.GenerateUniquePath(pathWithoutExtension + "_TEMP" + inputExtension);
                        System.IO.File.Move(this.initialInputPath, this.InputFilePath);
                    }
                }

                // Create output folders that doesn't exist.
                if (!PathHelpers.CreateFolders(path))
                {
                    this.ConversionFailed(Properties.Resources.ErrorFailToCreateOutputPathFolders);
                    return;
                }

                // Make the output path valid.
                try
                {
                    path = PathHelpers.GenerateUniquePath(path, this.OutputFilePaths);
                }
                catch (Exception exception)
                {
                    this.ConversionFailed(Properties.Resources.ErrorFailToGenerateUniqueOutputPath);
                    Debug.Log(exception.Message);
                    return;
                }

                this.OutputFilePaths[index] = path;
            }

            this.CurrentOutputFilePathIndex = 0;

            // Check if the input file is located on a cd drive.
            if (PathHelpers.IsOnCDDrive(this.InputFilePath))
            {
                this.StateFlags = ConversionFlags.CdDriveExtraction;
            }

            try
            {
                this.Initialize();
            }
            catch (Exception exception)
            {
                this.ConversionFailed(Properties.Resources.ErrorDuringJobInitialization);
                Debug.Log(exception.ToString());
                return;
            }

            if (this.State == ConversionState.Unknown)
            {
                this.State = ConversionState.Ready;
            }

            Debug.Log($"Job initialized: Preset: '{this.ConversionPreset.FullName}' Input: {this.InputFilePath} Output: {this.OutputFilePath}");

            if (this.State != ConversionState.Failed)
            {
                this.UserState = Properties.Resources.ConversionStateInQueue;
            }
        }

        public void StartConversion()
        {
            if (this.ConversionPreset == null)
            {
                throw new Exception("The conversion preset must be valid.");
            }

            if (this.State != ConversionState.Ready)
            {
                throw new Exception("Invalid conversion state.");
            }

            Debug.Log($"Convert file {this.InputFilePath} to {this.OutputFilePath}.");

            this.StartTime = DateTime.Now;
            this.State = ConversionState.InProgress;

            // Another process may have created the output file since the preparation of the job, never overwrite or delete it.
            this.outputFilesExistedBeforeConversion = this.AtLeastOneOutputFilesExists();
            if (this.outputFilesExistedBeforeConversion)
            {
                this.ConversionFailed(Properties.Resources.ErrorFailToGenerateUniqueOutputPath);
            }
            else
            {
                try
                {
                    this.Convert();
                }
                catch (Exception exception)
                {
                    this.ConversionFailed(exception.Message);
                }
            }

            this.StateFlags = ConversionFlags.None;

            if (this.State != ConversionState.Failed && !this.AtLeastOneOutputFilesExists())
            {
                this.ConversionFailed(Properties.Resources.ErrorCantFindOutputFiles);
            }

            if (this.State == ConversionState.Failed)
            {
                this.OnConversionFailed();
                this.RestoreInputFile();
            }
            else
            {
                this.OnConversionSucceed();
            }

            if (this.State == ConversionState.Done && !this.AllOutputFilesExists())
            {
                Debug.LogError(Properties.Resources.ErrorCantFindOutputFiles);
            }
            else if (this.State == ConversionState.Failed && this.AtLeastOneOutputFilesExists())
            {
                Debug.Log(Properties.Resources.ErrorConversionFailedWithOutput);
            }
        }

        public virtual void Cancel()
        {
            if (!this.IsCancelable())
            {
                return;
            }

            this.CancelIsRequested = true;
            this.ConversionFailed(Properties.Resources.ErrorCanceled);
        }

        /// <summary>
        /// Cancel a job that is still waiting in the queue.
        /// </summary>
        public void CancelBeforeStart()
        {
            if (this.State != ConversionState.Ready)
            {
                return;
            }

            this.CancelIsRequested = true;
            this.ConversionFailed(Properties.Resources.ErrorCanceled);
            this.RestoreInputFile();
        }

        protected virtual int GetOutputFilesCount()
        {
            return 1;
        }

        protected virtual void Convert()
        {
        }

        protected virtual void Initialize()
        {
        }

        protected virtual void OnConversionFailed()
        {
            Debug.Log("Conversion Failed.");

            if (this.outputFilesExistedBeforeConversion)
            {
                Debug.Log("The output files were not created by this job, keep them.");
                return;
            }

            for (int index = 0; index < this.OutputFilePaths.Length; index++)
            {
                string outputFilePath = this.OutputFilePaths[index];
                try
                {
                    if (System.IO.File.Exists(outputFilePath))
                    {
                        System.IO.File.Delete(outputFilePath);
                    }
                }
                catch (Exception exception)
                {
                    Debug.Log($"Can't delete file '{outputFilePath}' after conversion job failure.");
                    Debug.Log($"An exception as been thrown: {exception}.");
                }
            }
        }

        protected virtual void OnConversionSucceed()
        {
            Debug.Log("Conversion Succeed!");

            this.ChangeOutputFileTimestampToMatchOriginal();

            // Apply the input post conversion action (never touch the input file if the output may be incomplete).
            InputPostConversionAction postConversionAction = this.InputPostConversionAction;
            if (postConversionAction != InputPostConversionAction.None && (this.HasConversionWarnings || !this.AllOutputFilesExists()))
            {
                Debug.Log($"Some output files are missing or errors have been reported, keep the input file '{this.InputFilePath}'.");
                postConversionAction = InputPostConversionAction.None;
            }

            try
            {
                switch (postConversionAction)
                {
                    case InputPostConversionAction.None:
                        break;

                    case InputPostConversionAction.MoveInArchiveFolder:
                        string basePath = System.IO.Path.GetDirectoryName(this.initialInputPath);
                        string inputFilename = System.IO.Path.GetFileName(this.initialInputPath);
                        string archivePath = basePath + "\\" + this.ConversionPreset.ConversionArchiveFolderName;
                        if (!System.IO.Directory.Exists(archivePath))
                        {
                            System.IO.Directory.CreateDirectory(archivePath);
                        }

                        string newPath = PathHelpers.GenerateUniquePath(archivePath + "\\" + inputFilename);
                        System.IO.File.Move(this.InputFilePath, newPath);
                        Debug.Log($"Input file moved in archive folder: '{newPath}'");
                        break;

                    case InputPostConversionAction.Delete:
                        System.IO.File.Delete(this.InputFilePath);
                        Debug.Log($"Input file deleted: '{this.initialInputPath}'");
                        break;
                }
            }
            catch (Exception exception)
            {
                // The conversion itself succeeded. Without this, the job would stay in progress and block the queue forever.
                Debug.LogError($"The file has been converted but the original file '{this.InputFilePath}' can't be moved or deleted: {exception.Message}");
            }

            Debug.Log(string.Empty);

            this.Progress = 1f;
            this.State = ConversionState.Done;
            this.UserState = Properties.Resources.ConversionStateDone;
            Debug.Log("Conversion Done!");
        }

        protected void ConversionFailed(string exitingMessage)
        {
            Debug.Log($"Fail: {exitingMessage}");

            if (this.State == ConversionState.Failed)
            {
                // Already failed, don't override informations.
                return;
            }

            this.State = ConversionState.Failed;
            this.UserState = Properties.Resources.ConversionStateFailed;
            this.ErrorMessage = exitingMessage;
        }

        protected void NotifyPropertyChanged([CallerMemberName] string propertyName = "")
        {
            if (this.PropertyChanged != null)
            {
                this.PropertyChanged(this, new PropertyChangedEventArgs(propertyName));
            }
        }

        /// <summary>
        /// Give back its original name to an input file that has been renamed during the preparation of the job.
        /// </summary>
        private void RestoreInputFile()
        {
            if (this.InputFilePath == this.initialInputPath || !System.IO.File.Exists(this.InputFilePath) || System.IO.File.Exists(this.initialInputPath))
            {
                return;
            }

            try
            {
                System.IO.File.Move(this.InputFilePath, this.initialInputPath);
                this.InputFilePath = this.initialInputPath;
            }
            catch (Exception exception)
            {
                Debug.Log($"Can't rename '{this.InputFilePath}' to '{this.initialInputPath}': {exception.Message}");
            }
        }

        private void ChangeOutputFileTimestampToMatchOriginal()
        {
            Debug.Log("Changing output files timestamp to match original timestamp ...");

            var originalFileCreationTime = System.IO.File.GetCreationTimeUtc(this.InputFilePath);
            var originalFileLastAccesTime = System.IO.File.GetLastAccessTimeUtc(this.InputFilePath);
            var originalFileLastWriteTime = System.IO.File.GetLastWriteTimeUtc(this.InputFilePath);
            Debug.Log($"  original timestamp: {originalFileCreationTime}, {originalFileLastAccesTime}, {originalFileLastWriteTime}");

            for (int index = 0; index < this.OutputFilePaths.Length; index++)
            {
                string outputFilePath = this.OutputFilePaths[index];
                try
                {
                    System.IO.File.SetCreationTimeUtc(outputFilePath, originalFileCreationTime);
                    System.IO.File.SetLastAccessTimeUtc(outputFilePath, originalFileLastAccesTime);
                    System.IO.File.SetLastWriteTimeUtc(outputFilePath, originalFileLastWriteTime);
                    Debug.Log($"  output file '{outputFilePath}' timestamp changed");
                }
                catch (Exception exception)
                {
                    Debug.Log($"Can't change timestamp from file '{outputFilePath}'");
                    Debug.Log($"An exception as been thrown: {exception}.");
                }
            }

            Debug.Log("... timestamp matching finished.");
        }

        private bool AllOutputFilesExists()
        {
            for (int index = 0; index < this.OutputFilePaths.Length; index++)
            {
                string outputFilePath = this.OutputFilePaths[index];
                if (!System.IO.File.Exists(outputFilePath))
                {
                    return false;
                }
            }

            return true;
        }

        private bool AtLeastOneOutputFilesExists()
        {
            for (int index = 0; index < this.OutputFilePaths.Length; index++)
            {
                string outputFilePath = this.OutputFilePaths[index];
                if (System.IO.File.Exists(outputFilePath))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
