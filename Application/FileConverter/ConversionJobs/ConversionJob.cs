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
        private int step = 1;
        private int stepCount = 1;
        private string stepProgress = string.Empty;
        private RelayCommand cancelCommand;

        private readonly string initialInputPath;
        private int currentOutputFilePathIndex;
        private bool canDeleteOutputFiles = false;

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
            this.StepCount = 2;
            this.StepProgress = "0:42 / 1:10";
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
            this.UserState = Properties.Resources.ConversionStateInQueue;

            // Known before the preparation, that can already read the drive while the queue looks for other jobs to start.
            if (PathHelpers.IsOnCDDrive(inputFilePath))
            {
                this.StateFlags = ConversionFlags.CdDriveExtraction;
            }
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
                    // Not known yet: identify the job by its input file.
                    return this.InputFilePath;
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

        /// <summary>
        /// Gets the first output file, whatever the one being created.
        /// </summary>
        public string FirstOutputFilePath => this.OutputFilePaths == null || this.OutputFilePaths.Length == 0 ? this.InputFilePath : this.OutputFilePaths[0];

        public ConversionState State
        {
            get => this.state;

            private set
            {
                this.state = value;
                this.NotifyPropertyChanged();

                // There is no more application when the window has been closed before the end of the conversions.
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

        /// <summary>
        /// Gets the details of the progress: the current step when there are several ones, and what has been converted (number of pages, duration).
        /// </summary>
        public string ProgressDetails
        {
            get
            {
                if (this.StepCount <= 1)
                {
                    return this.StepProgress;
                }

                string stepDescription = string.Format(Properties.Resources.ProgressSteps, this.Step, this.StepCount);
                return string.IsNullOrEmpty(this.StepProgress) ? stepDescription : $"{stepDescription} · {this.StepProgress}";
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

        protected bool CancelIsRequested
        {
            get;
            private set;
        }

        /// <summary>
        /// Gets or sets the current step, starting from 1. The progress restarts from zero at each step.
        /// </summary>
        protected int Step
        {
            get => this.step;

            set
            {
                if (this.step == value)
                {
                    return;
                }

                this.step = value;
                this.NotifyPropertyChanged(nameof(this.ProgressDetails));
            }
        }

        protected int StepCount
        {
            get => this.stepCount;

            set
            {
                this.stepCount = value;
                this.NotifyPropertyChanged(nameof(this.ProgressDetails));
            }
        }

        /// <summary>
        /// Gets or sets what has been converted during the current step.
        /// </summary>
        protected string StepProgress
        {
            get => this.stepProgress;

            set
            {
                if (this.stepProgress == value)
                {
                    return;
                }

                this.stepProgress = value;
                this.NotifyPropertyChanged(nameof(this.ProgressDetails));
            }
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

        /// <summary>
        /// Gets the category of the conversion, used to limit the number of simultaneous conversions.
        /// </summary>
        public virtual ConversionJobCategory Category => ConversionJobCategory.Default;

        /// <summary>
        /// Gets a value indicating whether the preparation opens the document, to count its pages. The queue then prepares the job only when it
        /// starts, rather than opening every document before the first conversion.
        /// </summary>
        public virtual bool IsPreparationSlow => false;

        public virtual bool CanStartConversion(ConversionFlags conversionFlags)
        {
            return (conversionFlags & ConversionFlags.CdDriveExtraction) == 0;
        }

        public void PrepareConversion(params string[] outputFilePaths)
        {
            this.UserState = Properties.Resources.ConversionStatePrepareConversion;
            this.PrepareConversionInternal(outputFilePaths);

            if (this.State == ConversionState.Failed)
            {
                try
                {
                    // Release everything that has been acquired before the failure.
                    this.OnConversionFailed();
                }
                catch (Exception exception)
                {
                    Debug.Log($"Can't clean the job after a preparation failure: {exception}.");
                }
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
                int outputFilesCount;
                try
                {
                    outputFilesCount = this.GetOutputFilesCount();
                }
                catch (Exception exception)
                {
                    // The input file can't be read.
                    Debug.Log(exception.ToString());
                    this.ConversionFailed(Properties.Resources.ErrorDuringJobInitialization);
                    return;
                }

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

                if (path == this.InputFilePath)
                {
                    // If the input post conversion action is to move or delete the input file, change its name in order to keep the output name intact.
                    if (this.ConversionPreset.InputPostConversionAction == InputPostConversionAction.MoveInArchiveFolder ||
                        this.ConversionPreset.InputPostConversionAction == InputPostConversionAction.Delete)
                    {
                        string inputExtension = System.IO.Path.GetExtension(this.InputFilePath);
                        string pathWithoutExtension = this.InputFilePath.Substring(0, this.InputFilePath.Length - inputExtension.Length);
                        string temporaryInputPath = PathHelpers.ReserveUniquePath(pathWithoutExtension + "_TEMP" + inputExtension);
                        try
                        {
                            System.IO.File.Move(this.initialInputPath, temporaryInputPath);
                            this.InputFilePath = temporaryInputPath;
                        }
                        catch (Exception exception)
                        {
                            // The input file is probably locked by another application.
                            Debug.Log(exception.ToString());
                            this.ConversionFailed(exception.Message);
                            return;
                        }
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
                    path = PathHelpers.ReserveUniquePath(path);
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
            this.UserState = Properties.Resources.ConversionStateConversion;
            this.State = ConversionState.InProgress;
            
            try
            {
                foreach (string outputFilePath in this.OutputFilePaths)
                {
                    if (System.IO.File.Exists(outputFilePath))
                    {
                        // Created since the preparation, by another application: neither overwrite it nor delete it.
                        throw new Exception($"The file '{outputFilePath}' already exists.");
                    }
                }

                this.canDeleteOutputFiles = true;
                this.Convert();
            }
            catch (Exception exception)
            {
                this.ConversionFailed(exception.Message);
            }

            this.StateFlags = ConversionFlags.None;

            if (this.State != ConversionState.Failed && !this.AtLeastOneOutputFilesExists())
            {
                this.ConversionFailed(Properties.Resources.ErrorCantFindOutputFiles);
            }

            if (this.State == ConversionState.Failed)
            {
                this.OnConversionFailed();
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

            // Only delete the files created by this job.
            for (int index = 0; this.canDeleteOutputFiles && index < this.OutputFilePaths.Length; index++)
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

            this.RestoreInputFileName();
        }

        protected virtual void OnConversionSucceed()
        {
            Debug.Log("Conversion Succeed!");

            this.ChangeOutputFileTimestampToMatchOriginal();

            // Apply the input post conversion action (never touch the input file when some of the outputs are missing).
            InputPostConversionAction postConversionAction = this.InputPostConversionAction;
            if (postConversionAction != InputPostConversionAction.None && !this.AllOutputFilesExists())
            {
                Debug.Log("Some output files are missing, the input file is kept.");
                postConversionAction = InputPostConversionAction.None;
                this.RestoreInputFileName();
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
                // The conversion is done, but the input file is probably locked or read-only.
                Debug.Log($"Can't move or delete the input file '{this.InputFilePath}': {exception}.");
                this.RestoreInputFileName();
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

        /// <summary>
        /// Display the progress of a job executed by this one.
        /// </summary>
        /// <param name="subJob">The job executed by this one.</param>
        /// <param name="previousStepCount">The number of steps done before the sub job.</param>
        protected void CopyProgress(ConversionJob subJob, int previousStepCount)
        {
            this.Step = previousStepCount + subJob.Step;
            this.StepProgress = subJob.StepProgress;
            this.Progress = subJob.Progress;
        }

        protected void NotifyPropertyChanged([CallerMemberName] string propertyName = "")
        {
            if (this.PropertyChanged != null)
            {
                this.PropertyChanged(this, new PropertyChangedEventArgs(propertyName));
            }
        }

        /// <summary>
        /// Give back its original name to the input file, if it has been renamed to let the output file use this name.
        /// </summary>
        private void RestoreInputFileName()
        {
            if (this.InputFilePath == this.initialInputPath)
            {
                return;
            }

            try
            {
                if (System.IO.File.Exists(this.InputFilePath) && !System.IO.File.Exists(this.initialInputPath))
                {
                    System.IO.File.Move(this.InputFilePath, this.initialInputPath);
                    this.InputFilePath = this.initialInputPath;
                }
            }
            catch (Exception exception)
            {
                Debug.Log($"Can't rename '{this.InputFilePath}' to '{this.initialInputPath}': {exception}.");
            }
        }

        private void ChangeOutputFileTimestampToMatchOriginal()
        {
            Debug.Log("Changing output files timestamp to match original timestamp ...");

            DateTime originalFileCreationTime;
            DateTime originalFileLastAccesTime;
            DateTime originalFileLastWriteTime;
            try
            {
                originalFileCreationTime = System.IO.File.GetCreationTimeUtc(this.InputFilePath);
                originalFileLastAccesTime = System.IO.File.GetLastAccessTimeUtc(this.InputFilePath);
                originalFileLastWriteTime = System.IO.File.GetLastWriteTimeUtc(this.InputFilePath);
                Debug.Log($"  original timestamp: {originalFileCreationTime}, {originalFileLastAccesTime}, {originalFileLastWriteTime}");
            }
            catch (Exception exception)
            {
                // The input file may be unavailable (disconnected network drive for example).
                Debug.Log($"Can't read the timestamp of '{this.InputFilePath}': {exception}.");
                return;
            }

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
