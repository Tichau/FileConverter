// <copyright file="ConversionContext.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.ConversionJobs
{
    using System.Collections.Generic;
    using System.Threading;

    /// <summary>
    /// Receives the progress of a conversion, from any thread.
    /// </summary>
    public interface IConversionProgress
    {
        void SetStatus(string status);

        void SetStepCount(int count);

        /// <summary>
        /// Start a step, from 1. The progress restarts from zero at each step.
        /// </summary>
        void StartStep(int step);

        /// <param name="value">From 0 to 1.</param>
        /// <param name="details">What has been converted: number of pages, duration...</param>
        void Report(float value, string details);

        /// <summary>
        /// Tell which output file is being created, from 0.
        /// </summary>
        void SetOutputIndex(int index);

        /// <summary>
        /// The conversion can succeed with a damaged file: don't move or delete it.
        /// </summary>
        void KeepInputFile(string reason);

        void ReleaseCdDrive();
    }

    /// <summary>
    /// What a converter needs to convert one file, or to merge several ones.
    /// </summary>
    public sealed class ConversionContext
    {
        public ConversionContext(string inputPath, IReadOnlyList<string> outputPaths, IConversionProgress progress, CancellationToken cancellationToken)
            : this(new[] { inputPath }, outputPaths, progress, cancellationToken)
        {
        }

        public ConversionContext(IReadOnlyList<string> inputPaths, IReadOnlyList<string> outputPaths, IConversionProgress progress, CancellationToken cancellationToken)
        {
            this.InputPaths = inputPaths;
            this.OutputPaths = outputPaths;
            this.Progress = progress;
            this.CancellationToken = cancellationToken;
        }

        public string InputPath => this.InputPaths[0];

        /// <summary>
        /// Gets the files to merge, in their final order. There is only one for the other conversions.
        /// </summary>
        public IReadOnlyList<string> InputPaths { get; }

        public IReadOnlyList<string> OutputPaths { get; }

        public string OutputPath => this.OutputPaths[0];

        public IConversionProgress Progress { get; }

        public CancellationToken CancellationToken { get; }

        /// <summary>
        /// Create the context of another converter that does a part of this conversion.
        /// </summary>
        /// <param name="inputPath">The file to convert.</param>
        /// <param name="outputPaths">The files to create.</param>
        /// <param name="previousStepCount">The number of steps done before this part.</param>
        public ConversionContext CreatePart(string inputPath, IReadOnlyList<string> outputPaths, int previousStepCount)
        {
            return new ConversionContext(inputPath, outputPaths, new PartProgress(this.Progress, previousStepCount), this.CancellationToken);
        }

        private class PartProgress : IConversionProgress
        {
            private readonly IConversionProgress progress;
            private readonly int previousStepCount;

            public PartProgress(IConversionProgress progress, int previousStepCount)
            {
                this.progress = progress;
                this.previousStepCount = previousStepCount;
            }

            public void SetStatus(string status) => this.progress.SetStatus(status);

            public void SetStepCount(int count) => this.progress.SetStepCount(this.previousStepCount + count);

            public void StartStep(int step) => this.progress.StartStep(this.previousStepCount + step);

            public void Report(float value, string details) => this.progress.Report(value, details);

            public void SetOutputIndex(int index) => this.progress.SetOutputIndex(index);

            public void KeepInputFile(string reason) => this.progress.KeepInputFile(reason);

            public void ReleaseCdDrive() => this.progress.ReleaseCdDrive();
        }
    }
}
