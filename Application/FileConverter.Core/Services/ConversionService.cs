// <copyright file="ConversionService.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.Services
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading;

    using FileConverter.ConversionJobs;
    using FileConverter.Diagnostics;

    /// <summary>
    /// The queue of conversions.
    /// </summary>
    public class ConversionService : IConversionService
    {
        private readonly List<ConversionJob> conversionJobs = new List<ConversionJob>();
        private readonly List<ConversionJob> runningJobs = new List<ConversionJob>();

        private readonly int maximumJobCount;
        private readonly int maximumImageJobCount;
        private readonly int maximumHeavyJobCount;

        private Thread queueThread;

        /// <param name="maximumJobCount">The maximum number of simultaneous conversions, or 0 to choose it from the number of processors.</param>
        /// <param name="processorCount">The number of processors.</param>
        public ConversionService(int maximumJobCount, int processorCount)
        {
            this.maximumJobCount = maximumJobCount;
            this.maximumImageJobCount = maximumJobCount;
            this.maximumHeavyJobCount = maximumJobCount;
            if (maximumJobCount <= 0)
            {
                this.maximumJobCount = Math.Clamp(processorCount / 2, 2, 16);
                this.maximumImageJobCount = Math.Min(6, this.maximumJobCount);
                this.maximumHeavyJobCount = 2;
            }

            Debug.Log($"Simultaneous conversions: {this.maximumJobCount} ({this.maximumImageJobCount} for the images, {this.maximumHeavyJobCount} for the heavy conversions), {processorCount} processors.");
        }

        public event EventHandler<ConversionJobsTerminatedEventArgs> ConversionJobsTerminated;

        public IReadOnlyList<ConversionJob> ConversionJobs => this.conversionJobs;

        public void RegisterConversionJob(ConversionJob conversionJob) => this.conversionJobs.Add(conversionJob);

        public void ConvertFilesAsync()
        {
            this.queueThread = new Thread(this.ConvertFiles) { Name = "ConversionQueueThread" };
            this.queueThread.Start();
        }

        public void WaitForConversions() => this.queueThread?.Join();

        private void ConvertFiles()
        {
            // Prepare the conversions, except the slow ones that are prepared when they start.
            List<ConversionJob> pendingJobs = new List<ConversionJob>();
            foreach (ConversionJob job in this.conversionJobs)
            {
                if (!job.IsPreparationSlow)
                {
                    job.Prepare();
                }

                if (job.State != ConversionState.Failed)
                {
                    pendingJobs.Add(job);
                }
            }

            // A job runs until the end of its thread, even when it is already displayed as canceled.
            lock (this.runningJobs)
            {
                while (true)
                {
                    ConversionJob nextJob;
                    while ((nextJob = pendingJobs.Find(this.CanStart)) != null)
                    {
                        pendingJobs.Remove(nextJob);
                        this.runningJobs.Add(nextJob);
                        new Thread(this.Execute) { Name = "ConversionThread" }.Start(nextJob);
                    }

                    if (this.runningJobs.Count == 0)
                    {
                        break;
                    }

                    // Woken up by the end of a job. The timeout is for the CD drive, that a job can release before its end.
                    Monitor.Wait(this.runningJobs, 100);
                }
            }

            bool allConversionsSucceed = this.conversionJobs.TrueForAll(job => job.State == ConversionState.Done);
            this.ConversionJobsTerminated?.Invoke(this, new ConversionJobsTerminatedEventArgs(allConversionsSucceed));
        }

        private bool CanStart(ConversionJob job)
        {
            if (this.runningJobs.Count >= this.maximumJobCount || this.runningJobs.Exists(runningJob => runningJob.UsesCdDrive))
            {
                return false;
            }

            int sameCategoryCount = this.runningJobs.Count(runningJob => runningJob.Category == job.Category);
            switch (job.Category)
            {
                case ConversionJobCategory.Image:
                    return sameCategoryCount < this.maximumImageJobCount;

                case ConversionJobCategory.Heavy:
                    return sameCategoryCount < this.maximumHeavyJobCount;

                default:
                    return true;
            }
        }

        private void Execute(object parameter)
        {
            ConversionJob job = (ConversionJob)parameter;
            try
            {
                if (job.IsPreparationSlow)
                {
                    job.Prepare();
                }

                if (job.State == ConversionState.Ready)
                {
                    job.Convert();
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
                    this.runningJobs.Remove(job);
                    Monitor.Pulse(this.runningJobs);
                }
            }
        }
    }
}
