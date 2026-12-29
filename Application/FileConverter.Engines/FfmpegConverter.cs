// <copyright file="FfmpegConverter.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.Engines
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text.RegularExpressions;

    using FileConverter.ConversionJobs;
    using FileConverter.Diagnostics;

    /// <summary>
    /// Converts the videos and the audio files.
    /// </summary>
    internal sealed class FfmpegConverter : IConverter
    {
        private readonly ConversionPreset preset;
        private readonly EngineOptions options;

        public FfmpegConverter(ConversionPreset preset, EngineOptions options)
        {
            this.preset = preset;
            this.options = options;
        }

        public ConversionJobCategory Category => this.preset.OutputType is OutputType.Avi or OutputType.Mkv or OutputType.Mp4 or OutputType.Ogv or OutputType.Webm ?
            ConversionJobCategory.Heavy : ConversionJobCategory.Default;

        public bool CanCancel => true;

        public bool IsPreparationSlow => false;

        public bool CanRemoveInput => true;

        public int CountOutputFiles(string inputPath) => 1;

        public void Convert(ConversionContext context)
        {
            if (!File.Exists(this.options.FfmpegPath))
            {
                Debug.Log($"Can't find ffmpeg executable ({this.options.FfmpegPath}). Try to reinstall the application.");
                throw new ConversionException(Properties.Resources.ErrorCantFindFFMPEG);
            }

            FfmpegProcess ffmpeg = new FfmpegProcess(this.options.FfmpegPath);
            if (this.options.CopyStreamsWhenPossible && FfmpegStreamCopy.TryConvert(ffmpeg, this.preset, context, (converted, total) => this.Report(context, converted, total)))
            {
                return;
            }

            using (TemporaryFile palette = new TemporaryFile(Path.GetFileName(context.InputPath) + " - palette.png"))
            {
                IReadOnlyList<FfmpegPass> passes = FfmpegCommands.Create(this.preset, this.options.HardwareAcceleration, context.InputPath, context.OutputPath, palette.Path);
                context.Progress.SetStepCount(passes.Count);
                for (int index = 0; index < passes.Count; index++)
                {
                    context.Progress.StartStep(index + 1);
                    context.Progress.SetStatus(passes[index].Name ?? Properties.Resources.ConversionStateConversion);
                    this.Execute(ffmpeg, passes[index], context);
                }
            }
        }

        public void Dispose()
        {
        }

        private void Execute(FfmpegProcess ffmpeg, FfmpegPass pass, ConversionContext context)
        {
            TimeSpan duration = TimeSpan.Zero;
            string firstError = null;
            string lastLine = null;
            bool hasStopped = false;
            int exitCode = ffmpeg.Run(
                pass.Arguments,
                context.CancellationToken,
                line =>
                {
                    lastLine = string.IsNullOrWhiteSpace(line) ? lastLine : line;
                    if (FfmpegProcess.TryParseError(line, out string error, out bool isFatal))
                    {
                        firstError ??= error;
                        hasStopped |= isFatal;
                    }

                    if (duration == TimeSpan.Zero && FfmpegProcess.TryParseDuration(line, out TimeSpan lineDuration))
                    {
                        duration = lineDuration;
                    }
                },
                converted => this.Report(context, converted, duration));

            if (exitCode != 0 || hasStopped)
            {
                Debug.Log($"ffmpeg exited with code {exitCode}.");
                throw new ConversionException(firstError ?? lastLine ?? Properties.Resources.ErrorFailedToLaunchFFMPEG);
            }

            if (firstError == null && this.HasCustomLogLevel())
            {
                context.Progress.KeepInputFile("The log level of the custom command can hide the errors.");
            }

            if (firstError != null)
            {
                // ffmpeg converts what it can read of a damaged file. The user could need the original.
                context.Progress.KeepInputFile(firstError);
            }
        }

        private bool HasCustomLogLevel()
        {
            return this.preset.GetSettingsValue<bool>(ConversionPreset.ConversionSettingKeys.EnableFFMPEGCustomCommand) &&
                Regex.IsMatch(this.preset.GetSettingsValue<string>(ConversionPreset.ConversionSettingKeys.FFMPEGCustomCommand) ?? string.Empty, @"(^|[\s""])-(v|loglevel)(?>[\s""]+)(?!(level\+)?(warning|info|verbose|debug)([\s""]|$))");
        }

        private void Report(ConversionContext context, TimeSpan converted, TimeSpan total)
        {
            if (total <= TimeSpan.Zero)
            {
                return;
            }

            converted = converted > total ? total : converted;

            // The images have a duration too, but it is meaningless. A custom command can change the duration of the output.
            string details = string.Empty;
            if (total.TotalSeconds >= 1 && !this.preset.GetSettingsValue<bool>(ConversionPreset.ConversionSettingKeys.EnableFFMPEGCustomCommand))
            {
                // The hours of a TimeSpan format restart from zero after one day.
                string Format(TimeSpan duration) => total.TotalHours >= 1 ? $"{(int)duration.TotalHours}:{duration:mm\\:ss}" : duration.ToString(@"m\:ss");
                details = $"{Format(converted)} / {Format(total)}";
            }

            context.Progress.Report(converted.Ticks / (float)total.Ticks, details);
        }
    }
}
