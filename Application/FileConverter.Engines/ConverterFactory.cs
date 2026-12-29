// <copyright file="ConverterFactory.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.Engines
{
    using System;
    using System.IO;

    using FileConverter.ConversionJobs;

    /// <summary>
    /// The programs used by the converters, and the settings that don't depend on the preset.
    /// </summary>
    public sealed record EngineOptions
    {
        public string FfmpegPath { get; init; } = Path.Combine(AppContext.BaseDirectory, "ffmpeg.exe");

        public string GhostscriptPath { get; init; } = Path.Combine(AppContext.BaseDirectory, "gswin64c.exe");

        public TimeSpan GhostscriptTimeout { get; init; } = TimeSpan.FromMinutes(1);

        public HardwareAccelerationMode HardwareAcceleration { get; init; }

        public bool CopyStreamsWhenPossible { get; init; } = true;
    }

    /// <summary>
    /// Chooses the converter of a file.
    /// </summary>
    public sealed class ConverterFactory : IConverterFactory
    {
        private readonly EngineOptions options;

        public ConverterFactory(EngineOptions options)
        {
            this.options = options;
        }

        public IConverter Create(ConversionPreset preset, string inputPath)
        {
            if (preset.MergesInputFiles)
            {
                return new PdfMerger(preset);
            }

            string extension = Formats.GetExtension(inputPath);
            if (extension == "cda")
            {
                return new CdTrackConverter(preset, this);
            }

            switch (Formats.GetOfficeApplication(extension))
            {
                case OfficeApplication.Word:
                    return new WordConverter(preset, this);

                case OfficeApplication.Excel:
                    return new ExcelConverter(preset, this, this.options);

                case OfficeApplication.PowerPoint:
                    return new PowerPointConverter(preset, this);
            }

            switch (preset.OutputType)
            {
                case OutputType.Ico:
                    return new IcoConverter(preset, this.options);

                case OutputType.Gif:
                    return new GifConverter(preset, this.options, inputPath);

                case OutputType.Avif:
                case OutputType.Jpg:
                case OutputType.Pdf:
                case OutputType.Png:
                case OutputType.Webp:
                    return new MagickConverter(preset, this.options, inputPath);

                default:
                    return new FfmpegConverter(preset, this.options);
            }
        }
    }
}
