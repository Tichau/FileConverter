namespace FileConverter.Tests
{
    using System;
    using System.IO;

    using FileConverter.ConversionJobs;

    /// <summary>
    /// Creates the output files without converting anything.
    /// </summary>
    internal sealed class TestConverter : IConverter
    {
        public ConversionJobCategory Category { get; init; }

        public bool CanCancel { get; init; } = true;

        public bool IsPreparationSlow { get; init; }

        public bool CanRemoveInput { get; init; } = true;

        public Func<int> OnCount { get; init; } = () => 1;

        public Action<ConversionContext> OnConvert { get; init; } = CreateOutputs;

        public bool IsDisposed { get; private set; }

        public static void CreateOutputs(ConversionContext context)
        {
            foreach (string path in context.OutputPaths)
            {
                File.WriteAllText(path, "output");
            }
        }

        public int CountOutputFiles(string inputPath) => this.OnCount();

        public void Convert(ConversionContext context) => this.OnConvert(context);

        public void Dispose() => this.IsDisposed = true;
    }
}
