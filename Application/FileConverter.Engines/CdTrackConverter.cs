// <copyright file="CdTrackConverter.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.Engines
{
    using System;
    using System.IO;

    using FileConverter.ConversionJobs;
    using FileConverter.Diagnostics;

    using global::Ripper;

    using WaveLib;

    using Yeti.MMedia;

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
            if (drivePath.Length == 0 || !Array.Exists(CDDrive.GetCDDriveLetters(), letter => char.ToUpperInvariant(letter) == char.ToUpperInvariant(drivePath[0])))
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

            CDDrive drive = new CDDrive();
            bool isRemoved = false;
            int readSize;
            drive.CDRemoved += (sender, eventArgs) => isRemoved = true;
            if (!drive.Open(drivePath[0]))
            {
                throw new ConversionException(string.Format(Properties.Resources.ErrorFailToReadCDDrive, drivePath[0]));
            }

            try
            {
                if (!drive.IsCDReady() || !drive.Refresh() || !drive.LockCD())
                {
                    throw new ConversionException(Properties.Resources.ErrorCDDriveNotReady);
                }

                using (Stream stream = new FileStream(wavPath, FileMode.Create, FileAccess.Write))
                using (WaveWriter writer = new WaveWriter(stream, new WaveFormat(44100, 16, 2), drive.TrackSize(track)))
                {
                    readSize = drive.ReadTrack(
                        track,
                        (sender, eventArgs) => writer.Write(eventArgs.Data, 0, (int)eventArgs.DataSize),
                        (sender, eventArgs) =>
                        {
                            eventArgs.CancelRead |= isRemoved || context.CancellationToken.IsCancellationRequested;
                            context.Progress.Report((float)eventArgs.BytesRead / eventArgs.Bytes2Read, string.Empty);
                        });
                }

                drive.UnLockCD();
            }
            finally
            {
                drive.Close();
            }

            context.CancellationToken.ThrowIfCancellationRequested();
            if (isRemoved)
            {
                throw new ConversionException("The CD has been ejected.");
            }

            if (readSize < 0)
            {
                // The CD is probably scratched. The beginning of the track is not enough.
                throw new ConversionException(Properties.Resources.ErrorCDAExtractionFailed);
            }
        }
    }
}
