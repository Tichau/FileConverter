// <copyright file="ConversionJob.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.ConversionJobs
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Threading;
    using System.Windows.Input;

    using CommunityToolkit.Mvvm.ComponentModel;
    using CommunityToolkit.Mvvm.Input;

    using FileConverter.Diagnostics;

    /// <summary>
    /// The conversion of one file, or the merge of several ones: finds the output paths, runs the converter, then takes care of the files.
    /// </summary>
    public sealed class ConversionJob : ObservableObject, IConversionProgress
    {
        // ImageMagick doesn't support the paths of more than 259 characters, and the name of the temporary folder is added to this one.
        private const int MaximumPathLength = 240;

        private readonly IConverter converter;
        private readonly string initialInputPath;
        private readonly string[] otherInputPaths = Array.Empty<string>();
        private readonly RelayCommand cancelCommand;
        private readonly CancellationTokenSource cancellation = new CancellationTokenSource();
        private readonly SynchronizationContext synchronizationContext = SynchronizationContext.Current;
        private readonly object stateLock = new object();
        private readonly List<string> createdOutputPaths = new List<string>();

        private string[] outputFilePaths = Array.Empty<string>();
        private int outputIndex;

        // Beside the output files, in folders that nothing else uses.
        private readonly Dictionary<string, string> temporaryFolders = new Dictionary<string, string>();
        private bool keepInputFile;
        private bool isFinishing;

        private ConversionState state = ConversionState.Unknown;
        private string userState = string.Empty;
        private string errorMessage = string.Empty;
        private DateTime startTime;
        private float progress;
        private int step = 1;
        private int stepCount = 1;
        private string stepProgress = string.Empty;

        /// <summary>
        /// Initializes a new instance of the <see cref="ConversionJob"/> class, displayed by the designer.
        /// </summary>
        public ConversionJob()
        {
            this.cancelCommand = new RelayCommand(this.Cancel);
            this.InputFilePath = @"C:\Path\To\AVery\Long\Location\WithAVeryNiceFile.png";
            this.outputFilePaths = new[] { @"C:\Path\To\AVery\Long\Location\WithAVeryNiceFile.jpg" };
            this.userState = "Design Mode";
            this.startTime = DateTime.Now - TimeSpan.FromMinutes(1.2);
            this.state = ConversionState.InProgress;
            this.progress = 0.6f;
            this.stepCount = 2;
            this.stepProgress = "0:42 / 1:10";
        }

        public ConversionJob(ConversionPreset conversionPreset, string inputFilePath, IConverter converter)
            : this(conversionPreset, new[] { inputFilePath }, converter)
        {
        }

        /// <param name="conversionPreset">The preset.</param>
        /// <param name="inputFilePaths">The files to merge, in their final order. The first one gives its name to the output file.</param>
        /// <param name="converter">The converter.</param>
        public ConversionJob(ConversionPreset conversionPreset, IReadOnlyList<string> inputFilePaths, IConverter converter)
        {
            ArgumentNullException.ThrowIfNull(conversionPreset);
            ArgumentNullException.ThrowIfNull(converter);
            foreach (string path in inputFilePaths)
            {
                ArgumentException.ThrowIfNullOrEmpty(path);
            }

            if (inputFilePaths.Count > 1 && !conversionPreset.MergesInputFiles)
            {
                throw new ArgumentException("This preset converts a single file.", nameof(inputFilePaths));
            }

            this.ConversionPreset = conversionPreset;
            this.converter = converter;
            this.initialInputPath = inputFilePaths[0];
            this.InputFilePath = this.initialInputPath;
            this.otherInputPaths = inputFilePaths.Skip(1).ToArray();
            this.cancelCommand = new RelayCommand(this.Cancel, this.CanCancel);
            this.userState = Properties.Resources.ConversionStateInQueue;

            // Known before the preparation, that can already read the drive while the queue looks for other jobs to start.
            this.UsesCdDrive = inputFilePaths.Any(PathHelpers.IsOnCDDrive);
        }

        public ConversionPreset ConversionPreset { get; }

        public string InputFilePath { get; private set; }

        /// <summary>
        /// Gets the text displayed to identify the input: the path of the file, or the names of the merged files.
        /// </summary>
        public string InputDescription => this.IsMerge ? string.Join(", ", this.otherInputPaths.Prepend(this.initialInputPath).Select(Path.GetFileName)) : this.InputFilePath;

        /// <summary>
        /// Gets the output file being created. Until it is known, the input file identifies the job.
        /// </summary>
        public string OutputFilePath => this.outputFilePaths.Length == 0 ? this.InputFilePath : this.outputFilePaths[Math.Clamp(this.outputIndex, 0, this.outputFilePaths.Length - 1)];

        /// <summary>
        /// Gets the first output file, whatever the one being created.
        /// </summary>
        public string FirstOutputFilePath => this.outputFilePaths.Length == 0 ? this.InputFilePath : this.outputFilePaths[0];

        public ConversionState State
        {
            get => this.state;

            private set
            {
                this.SetProperty(ref this.state, value);
                if (this.synchronizationContext == null)
                {
                    this.cancelCommand.NotifyCanExecuteChanged();
                }
                else
                {
                    this.synchronizationContext.Post(_ => this.cancelCommand.NotifyCanExecuteChanged(), null);
                }
            }
        }

        public string UserState
        {
            get => this.userState;
            private set => this.SetProperty(ref this.userState, value);
        }

        public float Progress
        {
            get => this.progress;
            private set => this.SetProperty(ref this.progress, value);
        }

        /// <summary>
        /// Gets the details of the progress: the current step when there are several ones, and what has been converted (number of pages, duration).
        /// </summary>
        public string ProgressDetails
        {
            get
            {
                if (this.stepCount <= 1)
                {
                    return this.stepProgress;
                }

                string stepDescription = string.Format(Properties.Resources.ProgressSteps, this.step, this.stepCount);
                return string.IsNullOrEmpty(this.stepProgress) ? stepDescription : $"{stepDescription} · {this.stepProgress}";
            }
        }

        public DateTime StartTime
        {
            get => this.startTime;
            private set => this.SetProperty(ref this.startTime, value);
        }

        public string ErrorMessage
        {
            get => this.errorMessage;
            private set => this.SetProperty(ref this.errorMessage, value);
        }

        public ICommand CancelCommand => this.cancelCommand;

        public ConversionJobCategory Category => this.converter.Category;

        public bool IsPreparationSlow => this.converter.IsPreparationSlow;

        /// <summary>
        /// Gets a value indicating whether the job reads a CD. The drive is too slow to do anything else at the same time.
        /// </summary>
        public bool UsesCdDrive { get; private set; }

        public void Cancel()
        {
            if (!this.CanCancel())
            {
                return;
            }

            lock (this.stateLock)
            {
                if (this.isFinishing)
                {
                    return;
                }

                // Displayed now, even if the converter needs some time to stop.
                this.Fail(Properties.Resources.ErrorCanceled);
            }

            this.cancellation.Cancel();
        }

        public void Prepare()
        {
            this.UserState = Properties.Resources.ConversionStatePrepareConversion;
            try
            {
                if (!this.otherInputPaths.Prepend(this.initialInputPath).All(path => Formats.IsCompatible(this.ConversionPreset.OutputType, Formats.GetCategory(Formats.GetExtension(path)))))
                {
                    throw new ConversionException(Properties.Resources.ErrorInputTypeIncompatibleWithOutputType);
                }

                string[] paths = new string[this.converter.CountOutputFiles(this.initialInputPath)];
                for (int index = 0; index < paths.Length; index++)
                {
                    paths[index] = this.PrepareOutputPath(index, paths.Length);
                }

                this.outputFilePaths = paths;
                this.OnPropertyChanged(nameof(this.OutputFilePath));
                this.State = ConversionState.Ready;
                this.UserState = Properties.Resources.ConversionStateInQueue;
                Debug.Log($"Job initialized: Preset: '{this.ConversionPreset.FullName}' Input: {this.InputFilePath} Output: {this.OutputFilePath}");
            }
            catch (Exception exception)
            {
                Debug.Log(exception.ToString());
                this.Fail(exception is ConversionException ? exception.Message : Properties.Resources.ErrorDuringJobInitialization);
                this.converter.Dispose();
                this.OnFailed();
            }
        }

        public void Convert()
        {
            if (this.State != ConversionState.Ready)
            {
                throw new InvalidOperationException("Invalid conversion state.");
            }

            Debug.Log($"Convert file {this.InputFilePath} to {this.OutputFilePath}.");
            this.StartTime = DateTime.Now;
            this.UserState = Properties.Resources.ConversionStateConversion;
            this.State = ConversionState.InProgress;

            try
            {
                string[] temporaryPaths = Array.ConvertAll(this.outputFilePaths, this.GetTemporaryPath);
                this.converter.Convert(new ConversionContext(this.otherInputPaths.Prepend(this.InputFilePath).ToArray(), temporaryPaths, this, this.cancellation.Token));
                this.cancellation.Token.ThrowIfCancellationRequested();
                this.MoveOutputFiles(temporaryPaths);
            }
            catch (Exception exception)
            {
                if (!(exception is ConversionException || exception is OperationCanceledException))
                {
                    Debug.Log(exception.ToString());
                }

                this.Fail(exception.Message);
            }
            finally
            {
                // Closes the documents, before moving or deleting the files.
                this.converter.Dispose();
                this.UsesCdDrive = false;
                this.DeleteTemporaryFolders();

                // Too late to cancel: the input file can be deleted now.
                lock (this.stateLock)
                {
                    this.isFinishing = true;
                }
            }

            if (this.State == ConversionState.Failed)
            {
                this.OnFailed();
            }
            else
            {
                this.OnSucceeded();
            }
        }

        void IConversionProgress.SetStatus(string status)
        {
            lock (this.stateLock)
            {
                // Don't hide the failure when the job is canceled.
                if (this.State == ConversionState.InProgress)
                {
                    this.UserState = status;
                }
            }
        }

        void IConversionProgress.SetStepCount(int count)
        {
            this.stepCount = count;
            this.OnPropertyChanged(nameof(this.ProgressDetails));
        }

        void IConversionProgress.StartStep(int step)
        {
            this.step = step;
            this.stepProgress = string.Empty;
            this.Progress = 0f;
            this.OnPropertyChanged(nameof(this.ProgressDetails));
        }

        void IConversionProgress.Report(float value, string details)
        {
            this.Progress = value;
            if (this.stepProgress != details)
            {
                this.stepProgress = details;
                this.OnPropertyChanged(nameof(this.ProgressDetails));
            }
        }

        void IConversionProgress.SetOutputIndex(int index)
        {
            this.outputIndex = index;
            this.OnPropertyChanged(nameof(this.OutputFilePath));
        }

        void IConversionProgress.KeepInputFile(string reason)
        {
            Debug.Log($"The input file will be kept: {reason}");
            this.keepInputFile = true;
        }

        void IConversionProgress.ReleaseCdDrive() => this.UsesCdDrive = false;

        private bool IsMerge => this.ConversionPreset?.MergesInputFiles == true;

        private bool CanCancel() => this.State == ConversionState.InProgress && !this.isFinishing && this.converter.CanCancel;

        /// <summary>
        /// Get where to create an output file. Its name is the final one, because some formats contain it.
        /// </summary>
        private string GetTemporaryPath(string outputPath)
        {
            string folder = Path.GetDirectoryName(outputPath);
            string name = Path.GetFileName(outputPath);
            if (outputPath.Length > MaximumPathLength)
            {
                folder = Path.GetTempPath();
                name = Array.IndexOf(this.outputFilePaths, outputPath) + Path.GetExtension(name);
            }

            if (!this.temporaryFolders.TryGetValue(folder, out string temporaryFolder))
            {
                temporaryFolder = Path.Combine(folder, "~" + Path.GetRandomFileName());
                this.temporaryFolders.Add(folder, temporaryFolder);
                Directory.CreateDirectory(temporaryFolder).Attributes |= FileAttributes.Hidden;
            }

            return Path.Combine(temporaryFolder, name);
        }

        private void MoveOutputFiles(string[] temporaryPaths)
        {
            for (int index = 0; index < temporaryPaths.Length; index++)
            {
                while (File.Exists(temporaryPaths[index]))
                {
                    try
                    {
                        if (this.outputFilePaths[index].Length > MaximumPathLength)
                        {
                            // A file moved from the temporary folder of the user would keep its permissions.
                            File.Copy(temporaryPaths[index], this.outputFilePaths[index], false);
                        }
                        else
                        {
                            File.Move(temporaryPaths[index], this.outputFilePaths[index]);
                        }

                        this.createdOutputPaths.Add(this.outputFilePaths[index]);
                        break;
                    }
                    catch (IOException) when (File.Exists(this.outputFilePaths[index]))
                    {
                        // Created since the preparation, by another application or another conversion.
                        this.outputFilePaths[index] = PathHelpers.ReserveUniquePath(this.outputFilePaths[index]);
                        this.OnPropertyChanged(nameof(this.OutputFilePath));
                    }
                }
            }

            if (this.createdOutputPaths.Count == 0)
            {
                throw new ConversionException(Properties.Resources.ErrorCantFindOutputFiles);
            }
        }

        private string PrepareOutputPath(int index, int count)
        {
            string path = this.ConversionPreset.GenerateOutputFilePath(this.initialInputPath, index + 1, count);
            if (!PathHelpers.IsPathValid(path))
            {
                Debug.Log($"Invalid output path generated: {path} from input: {this.InputFilePath}.");
                throw new ConversionException(Properties.Resources.ErrorInvalidOutputPath);
            }

            // If the input file will be moved or deleted, change its name in order to keep the output name intact.
            // Not for a merge: its result is another document, that should not look like one of the merged files.
            if (!this.IsMerge && path == this.InputFilePath && this.ConversionPreset.InputPostConversionAction != InputPostConversionAction.None)
            {
                string extension = Path.GetExtension(this.InputFilePath);
                string temporaryPath = PathHelpers.ReserveUniquePath(Path.ChangeExtension(this.InputFilePath, null) + "_TEMP" + extension);
                try
                {
                    File.Move(this.initialInputPath, temporaryPath);
                }
                catch (Exception exception)
                {
                    // The input file is probably locked by another application.
                    throw new ConversionException(exception.Message);
                }

                this.InputFilePath = temporaryPath;
            }

            if (!PathHelpers.CreateFolders(path))
            {
                throw new ConversionException(Properties.Resources.ErrorFailToCreateOutputPathFolders);
            }

            return PathHelpers.ReserveUniquePath(path);
        }

        private void DeleteTemporaryFolders()
        {
            foreach (string folder in this.temporaryFolders.Values)
            {
                try
                {
                    Directory.Delete(folder, true);
                }
                catch (Exception exception)
                {
                    Debug.Log($"Can't delete the temporary folder '{folder}': {exception}.");
                }
            }
        }

        private bool HasMissingOutput() => this.createdOutputPaths.Count(File.Exists) < this.outputFilePaths.Length;

        private void Fail(string message)
        {
            lock (this.stateLock)
            {
                if (this.State == ConversionState.Failed)
                {
                    // Keep the first reason.
                    return;
                }

                Debug.Log($"Fail: {message}");
                this.State = ConversionState.Failed;
                this.UserState = Properties.Resources.ConversionStateFailed;
                this.ErrorMessage = message;
            }
        }

        private void OnFailed()
        {
            Debug.Log("Conversion Failed.");

            // Only delete the files created by this job.
            foreach (string path in this.createdOutputPaths)
            {
                try
                {
                    File.Delete(path);
                }
                catch (Exception exception)
                {
                    Debug.Log($"Can't delete file '{path}' after conversion job failure: {exception}.");
                }
            }

            this.RestoreInputFileName();
        }

        private void OnSucceeded()
        {
            Debug.Log("Conversion Succeed!");
            this.CopyInputTimestamps();
            this.ApplyInputPostConversionAction();

            this.Progress = 1f;
            this.State = ConversionState.Done;
            this.UserState = Properties.Resources.ConversionStateDone;
            Debug.Log("Conversion Done!");

            if (this.HasMissingOutput())
            {
                Debug.LogError(Properties.Resources.ErrorCantFindOutputFiles);
            }
        }

        private void ApplyInputPostConversionAction()
        {
            InputPostConversionAction action = this.converter.CanRemoveInput ? this.ConversionPreset.InputPostConversionAction : InputPostConversionAction.None;
            if (action != InputPostConversionAction.None && (this.keepInputFile || this.HasMissingOutput()))
            {
                Debug.Log("The input file is kept, because it is damaged or some output files are missing.");
                action = InputPostConversionAction.None;
            }

            this.ApplyPostConversionAction(action, this.InputFilePath, this.initialInputPath);
            foreach (string path in this.otherInputPaths)
            {
                this.ApplyPostConversionAction(action, path, path);
            }

            this.RestoreInputFileName();
        }

        private void ApplyPostConversionAction(InputPostConversionAction action, string path, string initialPath)
        {
            try
            {
                switch (action)
                {
                    case InputPostConversionAction.MoveInArchiveFolder:
                        string archiveFolder = Path.Combine(Path.GetDirectoryName(initialPath), this.ConversionPreset.ConversionArchiveFolderName);
                        Directory.CreateDirectory(archiveFolder);
                        string archivePath = PathHelpers.GenerateUniquePath(Path.Combine(archiveFolder, Path.GetFileName(initialPath)));
                        File.Move(path, archivePath);
                        Debug.Log($"Input file moved in archive folder: '{archivePath}'");
                        return;

                    case InputPostConversionAction.Delete:
                        File.Delete(path);
                        Debug.Log($"Input file deleted: '{initialPath}'");
                        return;
                }
            }
            catch (Exception exception)
            {
                // The conversion is done, but the input file is probably locked or read-only.
                Debug.Log($"Can't move or delete the input file '{path}': {exception}.");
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
                if (File.Exists(this.InputFilePath) && !File.Exists(this.initialInputPath))
                {
                    File.Move(this.InputFilePath, this.initialInputPath);
                    this.InputFilePath = this.initialInputPath;
                }
            }
            catch (Exception exception)
            {
                Debug.Log($"Can't rename '{this.InputFilePath}' to '{this.initialInputPath}': {exception}.");
            }
        }

        private void CopyInputTimestamps()
        {
            if (this.IsMerge)
            {
                // This is a new document.
                return;
            }

            try
            {
                FileInfo input = new FileInfo(this.InputFilePath);
                foreach (string path in this.createdOutputPaths)
                {
                    File.SetCreationTimeUtc(path, input.CreationTimeUtc);
                    File.SetLastAccessTimeUtc(path, input.LastAccessTimeUtc);
                    File.SetLastWriteTimeUtc(path, input.LastWriteTimeUtc);
                }
            }
            catch (Exception exception)
            {
                // The input file may be unavailable (disconnected network drive for example).
                Debug.Log($"Can't copy the timestamps of '{this.InputFilePath}': {exception}.");
            }
        }
    }
}
