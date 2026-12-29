// <copyright file="IcoConverter.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.Engines
{
    using System.IO;

    using FileConverter.ConversionJobs;

    using Keys = FileConverter.ConversionPreset.ConversionSettingKeys;

    /// <summary>
    /// Resizes the image to the size of an icon, then creates the icon with ffmpeg.
    /// </summary>
    internal sealed class IcoConverter : IConverter
    {
        private readonly EngineOptions options;
        private readonly FfmpegConverter ffmpeg;

        public IcoConverter(ConversionPreset preset, EngineOptions options)
        {
            this.options = options;
            this.ffmpeg = new FfmpegConverter(preset, options);
        }

        public ConversionJobCategory Category => ConversionJobCategory.Image;

        public bool CanCancel => true;

        public bool IsPreparationSlow => false;

        public bool CanRemoveInput => true;

        public int CountOutputFiles(string inputPath) => 1;

        public void Convert(ConversionContext context)
        {
            ConversionPreset pngPreset = new ConversionPreset("To compatible image", OutputType.Png);
            pngPreset.SetSettingsValue(Keys.ImageClampSizePowerOf2, "True");
            pngPreset.SetSettingsValue(Keys.ImageMaximumSize, "256");

            using (TemporaryFile png = new TemporaryFile(Path.GetFileName(context.OutputPath) + ".png"))
            using (MagickConverter magick = new MagickConverter(pngPreset, this.options, context.InputPath))
            {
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
