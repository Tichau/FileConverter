// <copyright file="GifConverter.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.Engines
{
    using System.IO;

    using FileConverter.ConversionJobs;

    /// <summary>
    /// Creates the gif with ffmpeg. The images that it could not read are first converted to png.
    /// </summary>
    internal sealed class GifConverter : IConverter
    {
        private readonly EngineOptions options;
        private readonly FfmpegConverter ffmpeg;
        private readonly bool isPngNeeded;

        public GifConverter(ConversionPreset preset, EngineOptions options, string inputPath)
        {
            string extension = Formats.GetExtension(inputPath);
            this.options = options;
            this.ffmpeg = new FfmpegConverter(preset, options);
            this.isPngNeeded = Formats.GetCategory(extension) == FormatCategories.Image && extension != "png";
        }

        public ConversionJobCategory Category => ConversionJobCategory.Image;

        public bool CanCancel => true;

        public bool IsPreparationSlow => false;

        public bool CanRemoveInput => true;

        public int CountOutputFiles(string inputPath) => 1;

        public void Convert(ConversionContext context)
        {
            if (!this.isPngNeeded)
            {
                this.ffmpeg.Convert(context);
                return;
            }

            using (TemporaryFile png = new TemporaryFile(Path.GetFileName(context.OutputPath) + ".png"))
            using (MagickConverter magick = new MagickConverter(new ConversionPreset("To compatible image", OutputType.Png), this.options, context.InputPath))
            {
                // The colors are indexed before the creation of the gif.
                context.Progress.SetStepCount(3);
                context.Progress.SetStatus(Properties.Resources.ConversionStateReadIntputImage);
                magick.Convert(context.CreatePart(context.InputPath, new[] { png.Path }, 0));
                context.CancellationToken.ThrowIfCancellationRequested();
                this.ffmpeg.Convert(context.CreatePart(png.Path, context.OutputPaths, 1));
            }
        }

        public void Dispose()
        {
        }
    }
}
