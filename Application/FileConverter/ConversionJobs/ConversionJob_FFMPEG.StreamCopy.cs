// <copyright file="ConversionJob_FFMPEG.StreamCopy.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.ConversionJobs
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using System.Text.RegularExpressions;

    /// <summary>
    /// Copy the video instead of encoding it again when only the container changes (mkv to mp4 for example). It is a lot faster and
    /// without quality loss. Inspired by FileConverter++ (https://github.com/SwatX18/FileConverterPlusPlus).
    /// </summary>
    public partial class ConversionJob_FFMPEG
    {
        // The default quality of the presets: a lower one is an explicit request for a smaller file.
        private const int MinimumVideoQualityToCopy = 28;
        private const int MinimumAudioBitrateToCopy = 128;

        // The avi files don't contain the presentation time of the frames, which is needed to copy them.
        private static readonly string[] StreamCopyInputExtensions = { ".3gp", ".3gpp", ".flv", ".m2ts", ".m4v", ".mkv", ".mov", ".mp4", ".mts", ".ts" };

        private static readonly Regex StreamRegex = new Regex(@"^\s*Stream #0:\d+(?:\[[^\]]*\])?(?:\([^)]*\))?: (Video|Audio): (\w+)(.*)$");
        private static readonly Regex RotationRegex = new Regex(@"display\s?matrix", RegexOptions.IgnoreCase);
        private static readonly Regex TimeRegex = new Regex(@"time=(\d+):(\d\d):(\d\d)\.(\d\d)");

        /// <summary>
        /// Try to convert the file without encoding the video.
        /// </summary>
        /// <returns>False if the normal conversion should be executed.</returns>
        private bool TryCopyStreams()
        {
            if (!this.CanCopyStreams())
            {
                return false;
            }

            // Without output file, ffmpeg only describes the input file.
            List<string> description = new List<string>();
            this.RunFFMPEG($"-hide_banner -i \"{this.InputFilePath}\"", description.Add);

            string blocker = this.ComputeStreamCopyArguments(description, out string encoderArgs);
            if (blocker == null && this.State != ConversionState.Failed && this.HasHiddenParts())
            {
                blocker = "some parts of the video could be hidden (trimmed clip), a copy would still contain them";
            }

            if (this.State == ConversionState.Failed)
            {
                return true;
            }

            if (blocker != null)
            {
                Diagnostics.Debug.Log($"Can't copy the streams: {blocker}.");
                return false;
            }

            string error = null;
            TimeSpan convertedDuration = TimeSpan.Zero;
            int exitCode = this.RunFFMPEG(
                $"-n -progress pipe:1 -i \"{this.InputFilePath}\" {encoderArgs} \"{this.OutputFilePath}\"",
                line =>
                {
                    Match match = TimeRegex.Match(line);
                    if (match.Success)
                    {
                        convertedDuration = new TimeSpan(0, int.Parse(match.Groups[1].Value), int.Parse(match.Groups[2].Value), int.Parse(match.Groups[3].Value), int.Parse(match.Groups[4].Value) * 10);
                        this.UpdateProgress(convertedDuration);
                    }
                    else if (line.Replace(this.InputFilePath, string.Empty).Replace(this.OutputFilePath, string.Empty).Contains("Error") ||
                        line.Contains("Non-monotonic DTS") ||
                        line.Contains("Timestamps are unset"))
                    {
                        // The timestamps are wrong when the parts removed from an edited video are copied too: ffmpeg only prints a warning.
                        error = line;
                    }
                });

            if (this.State == ConversionState.Failed)
            {
                // Canceled.
                return true;
            }

            if (exitCode != 0)
            {
                error = error ?? $"exit code {exitCode}";
            }
            else if (error == null)
            {
                // The duration printed during the copy can be the expected one even if the file is longer.
                TimeSpan outputDuration = TimeSpan.Zero;
                this.RunFFMPEG($"-hide_banner -i \"{this.OutputFilePath}\"", line => this.TryParseDuration(line, ref outputDuration));
                if (Math.Abs((outputDuration - this.fileDuration).TotalSeconds) > 0.5 || (this.fileDuration - convertedDuration).TotalSeconds > 1.0)
                {
                    error = $"the duration of the output is {outputDuration} ({convertedDuration} copied) instead of {this.fileDuration}";
                }
            }

            if (this.State == ConversionState.Failed)
            {
                // Canceled.
                return true;
            }

            if (error == null)
            {
                Diagnostics.Debug.Log("The video has been copied without re-encoding.");
                return true;
            }

            Diagnostics.Debug.Log($"Fail to copy the streams, encode them instead: {error}.");
            File.Delete(this.OutputFilePath);
            this.fileDuration = TimeSpan.Zero;
            return false;
        }

        /// <summary>
        /// The mov files can be trimmed without removing anything from the file.
        /// </summary>
        private bool HasHiddenParts()
        {
            string extension = Path.GetExtension(this.InputFilePath).ToLowerInvariant();
            if (extension != ".mov" && extension != ".3gp" && extension != ".3gpp")
            {
                return false;
            }

            try
            {
                return EditListReader.HasEditedTrack(this.InputFilePath);
            }
            catch (Exception exception)
            {
                Diagnostics.Debug.Log($"Can't check whether the video is trimmed: {exception.Message}");
                return true;
            }
        }

        private bool CanCopyStreams()
        {
            OutputType outputType = this.ConversionPreset.OutputType;
            if ((outputType != OutputType.Mp4 && outputType != OutputType.Mkv) || !this.settingsService.Settings.CopyStreamsWhenPossible)
            {
                return false;
            }

            string extension = Path.GetExtension(this.InputFilePath).ToLowerInvariant();
            if (Array.IndexOf(StreamCopyInputExtensions, extension) < 0)
            {
                return false;
            }

            if (outputType == OutputType.Mkv && (extension.StartsWith(".3g") || extension == ".m4v" || extension == ".mov" || extension == ".mp4"))
            {
                // These files can hide some parts of the video (trimmed clips). Mkv doesn't support it: the hidden parts would come back.
                return false;
            }

            // The only reason to convert a file to its own format is to encode it again.
            if (extension == (outputType == OutputType.Mkv ? ".mkv" : ".mp4") || extension == ".m4v")
            {
                return false;
            }

            return !this.ConversionPreset.GetSettingsValue<bool>(ConversionPreset.ConversionSettingKeys.EnableFFMPEGCustomCommand) &&
                this.ConversionPreset.GetSettingsValue<int>(ConversionPreset.ConversionSettingKeys.VideoQuality) >= MinimumVideoQualityToCopy &&
                Math.Abs(this.ConversionPreset.GetSettingsValue<float>(ConversionPreset.ConversionSettingKeys.VideoScale) - 1f) < 0.005f &&
                Math.Abs(this.ConversionPreset.GetSettingsValue<float>(ConversionPreset.ConversionSettingKeys.VideoRotation)) < 0.05f;
        }

        /// <returns>Why the video can't be copied, or null.</returns>
        private string ComputeStreamCopyArguments(List<string> description, out string encoderArgs)
        {
            encoderArgs = string.Empty;
            int videoCount = 0;
            bool canCopyAudio = this.ConversionPreset.GetSettingsValue<int>(ConversionPreset.ConversionSettingKeys.AudioBitrate) >= MinimumAudioBitrateToCopy;

            foreach (string line in description)
            {
                if (this.TryParseDuration(line, ref this.fileDuration))
                {
                    continue;
                }

                if (this.ConversionPreset.OutputType == OutputType.Mkv && RotationRegex.IsMatch(line))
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

            if (this.fileDuration <= TimeSpan.Zero)
            {
                return "unknown duration";
            }

            string audioArgs = "-an";
            if (this.ConversionPreset.GetSettingsValue<bool>(ConversionPreset.ConversionSettingKeys.EnableAudio))
            {
                int audioBitrate = this.ConversionPreset.GetSettingsValue<int>(ConversionPreset.ConversionSettingKeys.AudioBitrate);
                audioArgs = canCopyAudio ? "-c:a copy" : $"-c:a aac -qscale:a {this.AACBitrateToQualityIndex(audioBitrate)}";
            }

            encoderArgs = $"-c:v copy {audioArgs}";
            return null;
        }

        private bool TryParseDuration(string line, ref TimeSpan duration)
        {
            Match match = this.durationRegex.Match(line);
            if (match.Success)
            {
                duration = new TimeSpan(0, int.Parse(match.Groups[1].Value), int.Parse(match.Groups[2].Value), int.Parse(match.Groups[3].Value), int.Parse(match.Groups[4].Value) * 10);
            }

            return match.Success;
        }

        private int RunFFMPEG(string arguments, Action<string> onOutput)
        {
            Diagnostics.Debug.Log($"Execute command: {this.ffmpegProcessStartInfo.FileName} {arguments}.");
            this.ffmpegProcessStartInfo.Arguments = arguments;
            using (Process process = this.StartFFMPEG())
            {
                process.OutputDataReceived += (sender, eventArgs) => { };
                process.BeginOutputReadLine();

                string line;
                while ((line = process.StandardError.ReadLine()) != null)
                {

                    Diagnostics.Debug.Log($"ffmpeg output: {line}");
                    onOutput(line);
                }

                this.WaitForFFMPEG(process);
                return process.ExitCode;
            }
        }
    }
}
