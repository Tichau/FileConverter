// <copyright file="FfmpegStreamCopy.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.Engines
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Text.RegularExpressions;

    using FileConverter.ConversionJobs;
    using FileConverter.Diagnostics;

    using Keys = FileConverter.ConversionPreset.ConversionSettingKeys;

    /// <summary>
    /// Copy the video instead of encoding it again when only the container changes (mkv to mp4 for example). It is a lot faster and
    /// without quality loss. Inspired by FileConverter++ (https://github.com/SwatX18/FileConverterPlusPlus).
    /// </summary>
    internal static class FfmpegStreamCopy
    {
        // The default quality of the presets: a lower one is an explicit request for a smaller file.
        private const int MinimumVideoQualityToCopy = 28;
        private const int MinimumAudioBitrateToCopy = 128;

        // The avi files don't contain the presentation time of the frames, which is needed to copy them.
        private static readonly string[] InputExtensions = { "3gp", "3gpp", "flv", "m2ts", "m4v", "mkv", "mov", "mp4", "mts", "ts" };

        private static readonly Regex StreamRegex = new Regex(@"^\s*Stream #0:\d+(?:\[[^\]]*\])?(?:\([^)]*\))?: (Video|Audio): (\w+)(.*)$");
        private static readonly Regex RotationRegex = new Regex(@"display\s?matrix", RegexOptions.IgnoreCase);

        /// <summary>
        /// Try to convert the file without encoding the video.
        /// </summary>
        /// <returns>False if the normal conversion should be executed.</returns>
        public static bool TryConvert(FfmpegProcess ffmpeg, ConversionPreset preset, ConversionContext context, Action<TimeSpan, TimeSpan> onProgress)
        {
            if (!IsUseful(preset, Formats.GetExtension(context.InputPath)))
            {
                return false;
            }

            // Without output file, ffmpeg only describes the input file.
            List<string> description = new List<string>();
            ffmpeg.Run($"-hide_banner -i \"{context.InputPath}\"", context.CancellationToken, description.Add);

            string blocker = Analyze(preset, description, out string encoder, out TimeSpan duration);
            if (blocker == null && HasHiddenParts(context.InputPath))
            {
                blocker = "some parts of the video could be hidden (trimmed clip), a copy would still contain them";
            }

            if (blocker != null)
            {
                Debug.Log($"Can't copy the streams: {blocker}.");
                return false;
            }

            string error = Copy(ffmpeg, context, encoder, duration, onProgress);
            if (error == null)
            {
                Debug.Log("The video has been copied without re-encoding.");
                return true;
            }

            Debug.Log($"Fail to copy the streams, encode them instead: {error}.");
            File.Delete(context.OutputPath);
            return false;
        }

        /// <summary>
        /// Check whether the preset and the containers allow to copy the video.
        /// </summary>
        internal static bool IsUseful(ConversionPreset preset, string inputExtension)
        {
            OutputType outputType = preset.OutputType;
            if ((outputType != OutputType.Mp4 && outputType != OutputType.Mkv) || !InputExtensions.Contains(inputExtension))
            {
                return false;
            }

            // The mp4 family can hide some parts of the video (trimmed clips). Mkv doesn't support it: the hidden parts would come back.
            if (outputType == OutputType.Mkv && inputExtension is "3gp" or "3gpp" or "mov" or "mp4")
            {
                return false;
            }

            // The only reason to convert a file to its own format is to encode it again.
            if (inputExtension == outputType.ToString().ToLowerInvariant() || inputExtension == "m4v")
            {
                return false;
            }

            return !preset.GetSettingsValue<bool>(Keys.EnableFFMPEGCustomCommand) &&
                preset.GetSettingsValue<int>(Keys.VideoQuality) >= MinimumVideoQualityToCopy &&
                Math.Abs(preset.GetSettingsValue<float>(Keys.VideoScale) - 1f) < 0.005f &&
                Math.Abs(preset.GetSettingsValue<float>(Keys.VideoRotation)) < 0.05f;
        }

        /// <summary>
        /// Check whether the streams described by ffmpeg can be copied.
        /// </summary>
        /// <returns>Why the video can't be copied, or null.</returns>
        internal static string Analyze(ConversionPreset preset, IEnumerable<string> description, out string encoder, out TimeSpan duration)
        {
            encoder = null;
            duration = TimeSpan.Zero;
            int audioBitrate = preset.GetSettingsValue<int>(Keys.AudioBitrate);
            bool canCopyAudio = audioBitrate >= MinimumAudioBitrateToCopy;
            int videoCount = 0;

            foreach (string line in description)
            {
                if (FfmpegProcess.TryParseDuration(line, out TimeSpan lineDuration))
                {
                    duration = lineDuration;
                    continue;
                }

                if (preset.OutputType == OutputType.Mkv && RotationRegex.IsMatch(line))
                {
                    return "a lot of players don't support the rotation of the mkv files";
                }

                Match match = StreamRegex.Match(line);
                if (!match.Success)
                {
                    continue;
                }

                string codec = match.Groups[2].Value;
                if (match.Groups[1].Value == "Audio")
                {
                    canCopyAudio &= codec == "aac";
                    continue;
                }

                // Only copy what the normal conversion produces and every player supports: 8-bit 4:2:0 H.264.
                videoCount++;
                if (codec != "h264" || !Regex.IsMatch(match.Groups[3].Value, @", yuvj?420p[,(]"))
                {
                    return $"unsupported video ({line.Trim()})";
                }
            }

            if (videoCount != 1)
            {
                return $"{videoCount} video streams";
            }

            if (duration <= TimeSpan.Zero)
            {
                return "unknown duration";
            }

            string audio = "-an";
            if (preset.GetSettingsValue<bool>(Keys.EnableAudio))
            {
                audio = canCopyAudio ? "-c:a copy" : FfmpegCommands.AacForVideo(audioBitrate);
            }

            encoder = $"-c:v copy {audio}";
            return null;
        }

        /// <returns>Why the copy is wrong, or null.</returns>
        private static string Copy(FfmpegProcess ffmpeg, ConversionContext context, string encoder, TimeSpan duration, Action<TimeSpan, TimeSpan> onProgress)
        {
            string error = null;
            TimeSpan copiedDuration = TimeSpan.Zero;
            int exitCode = ffmpeg.Run(
                $"{FfmpegCommands.BaseArguments} -i \"{context.InputPath}\" {encoder} \"{context.OutputPath}\"",
                context.CancellationToken,
                line =>
                {
                    // The timestamps are wrong when the parts removed from an edited video are copied too: ffmpeg only prints a warning.
                    if (line.Contains("Non-monotonic DTS") || line.Contains("Timestamps are unset"))
                    {
                        error = line;
                    }

                    // The recordings often start with some frames that can't be decoded: they can be copied anyway.
                    if (FfmpegProcess.TryParseError(line, out string message, out bool isFatal))
                    {
                        context.Progress.KeepInputFile(message);
                        if (isFatal || message.Replace(context.InputPath, string.Empty).Replace(context.OutputPath, string.Empty).Contains("Error"))
                        {
                            error = line;
                        }
                    }
                },
                progress =>
                {
                    copiedDuration = progress;
                    onProgress(progress, duration);
                });

            if (exitCode != 0 || error != null)
            {
                return error ?? $"exit code {exitCode}";
            }

            // The duration printed during the copy can be the expected one even if the file is longer.
            TimeSpan outputDuration = TimeSpan.Zero;
            ffmpeg.Run($"-hide_banner -i \"{context.OutputPath}\"", context.CancellationToken, line =>
            {
                if (FfmpegProcess.TryParseDuration(line, out TimeSpan lineDuration))
                {
                    outputDuration = lineDuration;
                }
            });

            bool isWrong = Math.Abs((outputDuration - duration).TotalSeconds) > 0.5 || (duration - copiedDuration).TotalSeconds > 1.0;
            return isWrong ? $"the duration of the output is {outputDuration} ({copiedDuration} copied) instead of {duration}" : null;
        }

        /// <summary>
        /// The mov files can be trimmed without removing anything from the file.
        /// </summary>
        private static bool HasHiddenParts(string path)
        {
            if (Formats.GetExtension(path) is not ("mov" or "3gp" or "3gpp"))
            {
                return false;
            }

            try
            {
                return EditListReader.HasEditedTrack(path);
            }
            catch (Exception exception)
            {
                Debug.Log($"Can't check whether the video is trimmed: {exception.Message}");
                return true;
            }
        }
    }
}
