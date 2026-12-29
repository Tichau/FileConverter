// <copyright file="ConversionService.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.Services
{
    using System;
    using System.Collections.Generic;
    using System.Collections.ObjectModel;
    using System.Threading;

    using CommunityToolkit.Mvvm.ComponentModel;
    using CommunityToolkit.Mvvm.DependencyInjection;

    using FileConverter.ConversionJobs;
    using FileConverter.Diagnostics;

    public class ConversionService : ObservableObject, IConversionService
    {
        private readonly List<ConversionJob> conversionJobs = new List<ConversionJob>();
        private readonly List<ConversionJob> runningJobs = new List<ConversionJob>();

        private readonly int numberOfConversionThread = 1;
        private readonly int numberOfImageConversionThread = 1;
        private readonly int numberOfHeavyConversionThread = 1;

        private ISettingsService settingsService;
        private Thread conversionQueueThread;

        public ConversionService(ISettingsService settingsService) : this(settingsService, Environment.ProcessorCount)
        {
        }

        /// <remarks>Not public because it is only called directly by the tests.</remarks>
        internal ConversionService(ISettingsService settingsService, int processorCount)
        {
            if (settingsService == null)
            {
                throw new ArgumentNullException(nameof(settingsService));
            }

            this.settingsService = settingsService;

            this.ConversionJobs = this.conversionJobs.AsReadOnly();

            this.numberOfConversionThread = this.settingsService.Settings.MaximumNumberOfSimultaneousConversions;
            Debug.Log($"Maximum number of conversion threads: {this.numberOfConversionThread}");

            this.numberOfImageConversionThread = this.numberOfConversionThread;
            this.numberOfHeavyConversionThread = this.numberOfConversionThread;
            if (this.numberOfConversionThread <= 0)
            {
                this.numberOfConversionThread = System.Math.Min(16, System.Math.Max(2, processorCount / 2));
                this.numberOfImageConversionThread = System.Math.Min(6, this.numberOfConversionThread);
                this.numberOfHeavyConversionThread = 2;
                Debug.Log($"The number of processors on this computer is {processorCount}. Set the number of conversion threads to {this.numberOfConversionThread} ({this.numberOfImageConversionThread} for the images, {this.numberOfHeavyConversionThread} for the heavy conversions).");
            }
        }

        public event System.EventHandler<ConversionJobsTerminatedEventArgs> ConversionJobsTerminated;

        public ReadOnlyCollection<ConversionJob> ConversionJobs
        {
            get;
            private set;
        }

        public void RegisterConversionJob(ConversionJob conversionJob)
        {
            this.conversionJobs.Add(conversionJob);
            this.OnPropertyChanged(nameof(this.ConversionJobs));
        }

        public void ConvertFilesAsync()
        {
            this.conversionQueueThread = Helpers.InstantiateThread("ConversionQueueThread", this.ConvertFiles);
            this.conversionQueueThread.Start();
        }

        public void WaitForConversions()
        {
            this.conversionQueueThread?.Join();
        }

        private void ConvertFiles()
        {
            // Prepare conversions, except the slow ones that are prepared when they start.
            List<ConversionJob> pendingJobs = new List<ConversionJob>();
            foreach (ConversionJob conversionJob in this.conversionJobs)
            {
                if (!conversionJob.IsPreparationSlow)
                {
                    conversionJob.PrepareConversion();
                }

                if (conversionJob.IsPreparationSlow || conversionJob.State == ConversionState.Ready)
                {
                    pendingJobs.Add(conversionJob);
                }
            }

            // Convert! A job runs until the end of its thread, even when it is already displayed as canceled.
            while (true)
            {
                lock (this.runningJobs)
                {
                    ConversionJob nextJob;
                    while ((nextJob = pendingJobs.Find(this.CanStart)) != null)
                    {
                        pendingJobs.Remove(nextJob);
                        this.runningJobs.Add(nextJob);
                        Helpers.InstantiateThread(nextJob.GetType().Name, this.ExecuteConversionJob).Start(nextJob);
                    }

                    if (this.runningJobs.Count == 0)
                    {
                        break;
                    }

                    // Woken up by the end of a job. The timeout is for the flags of a job, that can change before its end.
                    Monitor.Wait(this.runningJobs, 100);
                }
            }

            // Copy the output files to the clipboard
            System.Collections.Specialized.StringCollection files = new System.Collections.Specialized.StringCollection();
            foreach (ConversionJob conversionJob in this.conversionJobs)
            {
                if (conversionJob.State == ConversionState.Done && !files.Contains(conversionJob.FirstOutputFilePath))
                {
                    files.Add(conversionJob.FirstOutputFilePath);
                }
            }

            if (this.settingsService.Settings.CopyFilesInClipboardAfterConversion && files.Count > 0)
            {
                Thread clipboardThread = Helpers.InstantiateThread("CopyFilesToClipboardThread", this.CopyFilesToClipboard);
                clipboardThread.SetApartmentState(ApartmentState.STA);
                clipboardThread.Start(files);
            }

            bool allConversionsSucceed = this.conversionJobs.TrueForAll(job => job.State == ConversionState.Done);
            this.ConversionJobsTerminated?.Invoke(this, new ConversionJobsTerminatedEventArgs(allConversionsSucceed));
        }

        private bool CanStart(ConversionJob conversionJob)
        {
            if (this.runningJobs.Count >= this.numberOfConversionThread)
            {
                return false;
            }

            ConversionFlags conversionFlags = ConversionFlags.None;
            int sameCategoryCount = 0;
            foreach (ConversionJob runningJob in this.runningJobs)
            {
                conversionFlags |= runningJob.StateFlags;
                sameCategoryCount += runningJob.Category == conversionJob.Category ? 1 : 0;
            }

            if (!conversionJob.CanStartConversion(conversionFlags))
            {
                return false;
            }

            switch (conversionJob.Category)
            {
                case ConversionJobCategory.Image:
                    return sameCategoryCount < this.numberOfImageConversionThread;

                case ConversionJobCategory.Heavy:
                    return sameCategoryCount < this.numberOfHeavyConversionThread;

                default:
                    return true;
            }
        }

        private void ExecuteConversionJob(object parameter)
        {
            ConversionJob conversionJob = (ConversionJob)parameter;
            try
            {
                if (conversionJob.IsPreparationSlow)
                {
                    conversionJob.PrepareConversion();
                }

                if (conversionJob.State == ConversionState.Ready)
                {
                    conversionJob.StartConversion();
                }
            }
            catch (Exception exception)
            {
                Debug.LogError($"Failure during conversion: {exception}");
            }
            finally
            {
                lock (this.runningJobs)
                {
                    this.runningJobs.Remove(conversionJob);
                    Monitor.Pulse(this.runningJobs);
                }
            }
        }
        private void CopyFilesToClipboard(object _filePaths)
        {
            try
            {
                System.Collections.Specialized.StringCollection FilePaths = _filePaths as System.Collections.Specialized.StringCollection;
                System.Windows.Forms.Clipboard.SetFileDropList(FilePaths);
                Debug.Log("Output files copied to the clipboard:");
                for (int index = 0; index < FilePaths.Count; index++)
                {
                    Debug.Log($"  {FilePaths[index]}");
                }
            }
            catch (Exception exception)
            {
                Debug.Log("Can't copy files to the clipboard.");
                Debug.Log($"An exception has been thrown: {exception}.");
            }
        }
    }
}
