// <copyright file="CdTrackConverter.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.Engines
{
    using System;
    using System.IO;

    using FileConverter.ConversionJobs;
    using FileConverter.Diagnostics;

    /// <summary>
    /// Extracts a track of an audio CD, then converts it.
    /// </summary>
    internal sealed class CdTrackConverter : IConverter
    {
        private readonly ConversionPreset preset;
        private readonly IConverterFactory factory;

        public CdTrackConverter(ConversionPreset preset, IConverterFactory factory)
        {
            this.preset = preset;
            this.factory = factory;
        }

        public ConversionJobCategory Category => ConversionJobCategory.Default;

        public bool CanCancel => true;

        public bool IsPreparationSlow => false;

        // The tracks can't be deleted from the CD.
        public bool CanRemoveInput => false;

        public int CountOutputFiles(string inputPath) => 1;

        public void Convert(ConversionContext context)
        {
            using (TemporaryFile wav = new TemporaryFile(Path.GetFileName(context.OutputPath) + ".wav"))
            {
                context.Progress.SetStepCount(2);
                context.Progress.SetStatus(Properties.Resources.ConversionStateExtraction);
                Extract(context, wav.Path);
                context.Progress.ReleaseCdDrive();

                Debug.Log($"CDA extracted to {wav.Path}.");
                context.Progress.SetStatus(Properties.Resources.ConversionStateConversion);
                using (IConverter converter = this.factory.Create(this.preset, wav.Path))
                {
                    converter.Convert(context.CreatePart(wav.Path, context.OutputPaths, 1));
                }
            }
        }

        public void Dispose()
        {
        }

        private static void Extract(ConversionContext context, string wavPath)
        {
            string drivePath = PathHelpers.GetPathDriveLetter(context.InputPath);
            if (drivePath.Length == 0 || !PathHelpers.IsOnCDDrive(context.InputPath))
            {
                throw new ConversionException(Properties.Resources.ErrorFailToRetrieveInputPathDriveLetter);
            }

            int track;
            try
            {
                track = PathHelpers.GetCDATrackNumber(context.InputPath);
            }
            catch (FormatException)
            {
                throw new ConversionException(Properties.Resources.ErrorFailToRetrieveTrackNumber);
            }

            using (AudioCd cd = AudioCd.Open(drivePath[0]))
            {
                if (cd == null)
                {
                    throw new ConversionException(string.Format(Properties.Resources.ErrorFailToReadCDDrive, drivePath[0]));
                }

                byte[] toc = cd.LockAndReadToc();
                if (toc == null || !AudioCd.TryFindTrack(toc, track, cd.ReadSecondSessionTrack(), out int firstSector, out int sectorCount))
                {
                    throw new ConversionException(Properties.Resources.ErrorCDDriveNotReady);
                }

                using (Stream stream = new FileStream(wavPath, FileMode.Create, FileAccess.Write))
                {
                    bool isComplete = cd.Extract(
                        firstSector,
                        sectorCount,
                        stream,
                        progress =>
                        {
                            context.CancellationToken.ThrowIfCancellationRequested();
                            context.Progress.Report(progress, string.Empty);
                        });
                    if (!isComplete)
                    {
                        // The CD is probably scratched. The beginning of the track is not enough.
                        throw new ConversionException(Properties.Resources.ErrorCDAExtractionFailed);
                    }
                }
            }
        }
    }
}
