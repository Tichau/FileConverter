// <copyright file="ConversionJob_FFMPEG.TargetSize.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.ConversionJobs
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text.RegularExpressions;

    /// <summary>
    /// Video compression with a maximum file size (see ConversionSettingKeys.VideoTargetSize).
    /// The bitrate is computed from the duration of the video, then corrected with the size of the encoded file until it fits.
    /// </summary>
    public partial class ConversionJob_FFMPEG
    {
        private const int MaximumTargetSizeAttempts = 4;
        private const int MaximumTargetSizeAttemptsWithGpu = 6;
        private const double MinimumVideoBitrate = 40000;

        // An attempt that uses less than this ratio of the maximum size is encoded again with a higher bitrate.
        private const double AcceptedSizeRatio = 0.96;

        // Under this number of bits per pixel, a smaller resolution looks better than the original one.
        private const double MinimumBitsPerPixel = 0.04;

        private static readonly int[] TargetSizeResolutions = { 2160, 1440, 1080, 900, 720, 540, 480, 360, 240 };

        private static readonly Regex probeDurationRegex = new Regex(@"Duration:\s*([0-9]+):([0-9][0-9]):([0-9][0-9]\.[0-9]+)");
        private static readonly Regex probeTimeRegex = new Regex(@"time=\s*([0-9]+):([0-9][0-9]):([0-9][0-9]\.[0-9]+)");
        private static readonly Regex probeVideoRegex = new Regex(@"Stream #.*Video:\s*(\w+)");
        private static readonly Regex probeAudioRegex = new Regex(@"Stream #.*Audio:\s*(\w+)");
        private static readonly Regex probeResolutionRegex = new Regex(@"\b([1-9][0-9]{1,4})x([1-9][0-9]{1,4})\b");
        private static readonly Regex probeFramerateRegex = new Regex(@"([0-9.]+) fps");
        private static readonly Regex probePixelFormatRegex = new Regex(@"\byuvj?420p\b");

        /// <summary>
        /// Read the maximum size of the output file from the preset.
        /// </summary>
        /// <param name="sizeInBytes">The maximum size in bytes (1 MB = 1 000 000 bytes), 0 if there is no limit.</param>
        /// <returns>Returns false if the setting is not a valid number.</returns>
        private bool TryGetTargetSize(out double sizeInBytes)
        {
            sizeInBytes = 0;

            string setting = this.ConversionPreset.GetSettingsValue(ConversionPreset.ConversionSettingKeys.VideoTargetSize);
            if (string.IsNullOrWhiteSpace(setting))
            {
                return true;
            }

            if (!double.TryParse(setting.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double sizeInMegabytes))
            {
                return false;
            }

            sizeInBytes = sizeInMegabytes * 1000000;
            return true;
        }

        private void ConvertToTargetSize()
        {
            string targetSizeName = (this.targetSizeInBytes / 1000000).ToString("0.##", CultureInfo.CurrentCulture);

            this.UserState = "Analysis";
            VideoInformation video = this.ReadVideoInformation();
            if (this.State == ConversionState.Failed)
            {
                return;
            }

            if (video.Duration <= 0 || video.Width == 0)
            {
                this.ConversionFailed(Properties.Resources.ErrorCantReadVideoInformation);
                return;
            }

            this.fileDuration = TimeSpan.FromSeconds(video.Duration);

            string temporaryFilesPrefix = "file-converter-" + Guid.NewGuid().ToString("N");
            string temporaryPath = Path.Combine(Path.GetTempPath(), temporaryFilesPrefix);
            string extension = Path.GetExtension(this.OutputFilePath);
            string attemptPath = temporaryPath + "-attempt" + extension;
            string bestPath = temporaryPath + "-best" + extension;

            try
            {
                if (!this.TryCopyStreams(video, attemptPath, bestPath) && this.State != ConversionState.Failed)
                {
                    this.EncodeToTargetSize(video, targetSizeName, temporaryPath, attemptPath, bestPath);
                }

                if (this.State != ConversionState.Failed)
                {
                    File.Move(bestPath, this.OutputFilePath);
                }
            }
            finally
            {
                foreach (string path in Directory.GetFiles(Path.GetTempPath(), temporaryFilesPrefix + "*"))
                {
                    try
                    {
                        File.Delete(path);
                    }
                    catch (Exception exception)
                    {
                        Diagnostics.Debug.Log($"Can't delete temporary file '{path}': {exception.Message}");
                    }
                }
            }
        }

        /// <summary>
        /// A compatible video that is already small enough is copied without any quality loss.
        /// </summary>
        private bool TryCopyStreams(VideoInformation video, string attemptPath, string bestPath)
        {
            bool enableAudio = this.ConversionPreset.GetSettingsValue<bool>(ConversionPreset.ConversionSettingKeys.EnableAudio);
            float scaleFactor = this.ConversionPreset.GetSettingsValue<float>(ConversionPreset.ConversionSettingKeys.VideoScale);
            float rotation = this.ConversionPreset.GetSettingsValue<float>(ConversionPreset.ConversionSettingKeys.VideoRotation);

            if (video.FileSize > this.targetSizeInBytes ||
                video.VideoCodec != "h264" ||
                !video.HasCompatiblePixelFormat ||
                (enableAudio && video.HasAudio && video.AudioCodec != "aac") ||
                Math.Abs(scaleFactor - 1f) >= 0.005f ||
                Math.Abs(rotation) >= 0.05f ||
                Path.GetExtension(this.InputFilePath).ToLowerInvariant() == ".avi")
            {
                return false;
            }

            string audioArgs = enableAudio && video.HasAudio ? "-map 0:a:0" : "-an";
            string arguments = $"{BaseArguments} -i \"{this.InputFilePath}\" -map 0:V:0 {audioArgs} -c copy -sn -dn {this.GetContainerArgs()} \"{attemptPath}\"";
            int exitCode = this.RunFFMPEG(arguments, null);
            if (this.State == ConversionState.Failed)
            {
                return false;
            }

            if (exitCode != 0 || !File.Exists(attemptPath) || new FileInfo(attemptPath).Length > this.targetSizeInBytes)
            {
                File.Delete(attemptPath);
                return false;
            }

            Diagnostics.Debug.Log("The video is already under the maximum size, streams have been copied.");
            File.Move(attemptPath, bestPath);
            return true;
        }

        private void EncodeToTargetSize(VideoInformation video, string targetSizeName, string temporaryPath, string attemptPath, string bestPath)
        {
            // Compute the bitrate that fills the maximum size (minus the size used by the container).
            double framerate = Math.Max(1, Math.Min(240, video.Framerate));
            double containerSize = 8192 + (video.Duration * ((framerate * 16) + (47 * 12)));
            double totalBitrate = ((this.targetSizeInBytes * 0.99) - containerSize) * 8 / video.Duration;

            double audioBitrate = 0;
            if (video.HasAudio && this.ConversionPreset.GetSettingsValue<bool>(ConversionPreset.ConversionSettingKeys.EnableAudio))
            {
                int presetAudioBitrate = this.ConversionPreset.GetSettingsValue<int>(ConversionPreset.ConversionSettingKeys.AudioBitrate) * 1000;
                audioBitrate = Math.Min(presetAudioBitrate, Math.Max(32000, totalBitrate * 0.12));
            }

            double availableBitrate = totalBitrate - audioBitrate;
            if (availableBitrate < MinimumVideoBitrate)
            {
                this.ConversionFailed(string.Format(Properties.Resources.ErrorVideoTooLongForTargetSize, targetSizeName));
                return;
            }

            // Using more bits than the source would only make the file bigger (recent codecs need fewer bits than h264 for the same quality).
            bool isRecentCodec = video.VideoCodec == "hevc" || video.VideoCodec == "vp9" || video.VideoCodec == "av1";
            double maximumBitrate = Math.Max(MinimumVideoBitrate, video.FileSize * 8 / video.Duration * (isRecentCodec ? 1.6 : 1));
            double videoBitrate = Math.Min(availableBitrate, maximumBitrate);

            string filters = this.ComputeTargetSizeFilters(video, framerate, videoBitrate, availableBitrate < maximumBitrate, maximumBitrate);
            VideoEncodingSpeed encodingSpeed = this.ConversionPreset.GetSettingsValue<VideoEncodingSpeed>(ConversionPreset.ConversionSettingKeys.VideoEncodingSpeed);
            string audioArgs = audioBitrate > 0 ? $"-map 0:a:0 -c:a aac -b:a {(int)audioBitrate} -ac 2" : "-an";

            // The gpu encoder does its two passes in a single execution.
            bool useGpu = this.settingsService.Settings.HardwareAccelerationMode == Helpers.HardwareAccelerationMode.CUDA;

            string GetGpuVideoArgs()
            {
                return $"-map 0:V:0 -c:v h264_nvenc -preset {this.H264EncodingSpeedToNVENCPreset(encodingSpeed)} -tune hq -profile:v high -rc vbr -multipass fullres -rc-lookahead 32 -spatial-aq 1 -bf 3 -b:v {(long)videoBitrate} -maxrate {(long)(videoBitrate * 2)} -bufsize {(long)(videoBitrate * 4)} -vf \"{filters}\" -sn -dn";
            }

            string GetVideoArgs(int pass)
            {
                return $"-map 0:V:0 -c:v libx264 -preset {this.H264EncodingSpeedToPreset(encodingSpeed)} -b:v {(long)videoBitrate} -pass {pass} -passlogfile \"{temporaryPath}\" -vf \"{filters}\" -sn -dn";
            }

            void ExecuteAnalysisPass()
            {
                this.passProgressStart = 0f;
                this.passProgressLength = 0.4f;
                this.ExecutePass(new FFMpegPass("Analysis", $"{BaseArguments} -i \"{this.InputFilePath}\" {GetVideoArgs(1)} -an -f null NUL", string.Empty));

                this.passProgressStart = 0.4f;
                this.passProgressLength = 0.6f;
            }

            if (!useGpu)
            {
                ExecuteAnalysisPass();
            }

            double fittingBitrate = 0;
            double exceedingBitrate = 0;
            long bestSize = 0;
            for (int attempt = 0; attempt < (useGpu ? MaximumTargetSizeAttemptsWithGpu : MaximumTargetSizeAttempts) && this.State != ConversionState.Failed; attempt++)
            {
                File.Delete(attemptPath);
                string inputArgs = useGpu ? $"-hwaccel cuda -i \"{this.InputFilePath}\" {GetGpuVideoArgs()}" : $"-i \"{this.InputFilePath}\" {GetVideoArgs(2)}";
                bool succeeded = this.ExecutePass(new FFMpegPass($"{BaseArguments} {inputArgs} {audioArgs} {this.GetContainerArgs()} \"{attemptPath}\""), !useGpu);
                if (this.State == ConversionState.Failed)
                {
                    return;
                }

                if (!succeeded)
                {
                    if (bestSize > 0)
                    {
                        break;
                    }

                    // Old driver, unsupported resolution, too many encoding sessions...
                    Diagnostics.Debug.Log("The gpu can't encode this video, use the cpu.");
                    useGpu = false;
                    fittingBitrate = 0;
                    exceedingBitrate = 0;
                    videoBitrate = Math.Min(availableBitrate, maximumBitrate);
                    ExecuteAnalysisPass();
                    attempt = -1;
                    continue;
                }

                long size = new FileInfo(attemptPath).Length;
                Diagnostics.Debug.Log($"Attempt {attempt + 1}: video bitrate {videoBitrate:0}, size {size} bytes (maximum {this.targetSizeInBytes:0}).");

                if (size <= this.targetSizeInBytes)
                {
                    if (size > bestSize)
                    {
                        File.Delete(bestPath);
                        File.Move(attemptPath, bestPath);
                        bestSize = size;
                    }

                    fittingBitrate = videoBitrate;
                    if (size >= this.targetSizeInBytes * AcceptedSizeRatio || videoBitrate >= maximumBitrate)
                    {
                        break;
                    }
                }
                else
                {
                    exceedingBitrate = videoBitrate;
                }

                // Correct the bitrate for the next attempt, the analysis pass doesn't need to be executed again.
                double nextBitrate = videoBitrate * this.targetSizeInBytes / size * 0.985;
                if (exceedingBitrate > 0 && nextBitrate >= exceedingBitrate)
                {
                    nextBitrate = fittingBitrate > 0 ? (fittingBitrate + exceedingBitrate) / 2 : exceedingBitrate * 0.95;
                }

                if (fittingBitrate > 0 && nextBitrate <= fittingBitrate)
                {
                    nextBitrate = exceedingBitrate > 0 ? (fittingBitrate + exceedingBitrate) / 2 : fittingBitrate * 1.05;
                }

                nextBitrate = Math.Min(nextBitrate, maximumBitrate);
                if (fittingBitrate > 0 && nextBitrate <= fittingBitrate * 1.01)
                {
                    break;
                }

                videoBitrate = nextBitrate;
            }

            if (this.State != ConversionState.Failed && bestSize == 0)
            {
                this.ConversionFailed(string.Format(Properties.Resources.ErrorCantReachTargetSize, targetSizeName));
            }
        }

        private string ComputeTargetSizeFilters(VideoInformation video, double framerate, double videoBitrate, bool isLimitedBySize, double sourceBitrate)
        {
            float scaleFactor = this.ConversionPreset.GetSettingsValue<float>(ConversionPreset.ConversionSettingKeys.VideoScale);
            double shortSide = Math.Min(video.Width, video.Height) * scaleFactor;
            double pixelsPerSecond = video.Width * (double)video.Height * scaleFactor * scaleFactor * framerate;

            // Ratio between the available bitrate and the one needed to look good with the original resolution.
            double ratio = isLimitedBySize ? videoBitrate / Math.Min(MinimumBitsPerPixel * pixelsPerSecond, sourceBitrate * 0.5) : 1;

            string framerateFilter = string.Empty;
            int maximumShortSide = 0;
            if (ratio < 1)
            {
                if (framerate > 31 && ratio < 0.5)
                {
                    framerateFilter = "fps=30,";
                    ratio = Math.Min(1, ratio * framerate / 30);
                }

                double wantedShortSide = Math.Max(240, shortSide * Math.Sqrt(ratio) * 1.05);
                maximumShortSide = Array.Find(TargetSizeResolutions, resolution => resolution <= wantedShortSide);
                if (maximumShortSide >= shortSide)
                {
                    maximumShortSide = 0;
                }
            }

            return framerateFilter + ConversionJob_FFMPEG.ComputeTransformArgs(this.ConversionPreset, maximumShortSide);
        }

        private string GetContainerArgs()
        {
            // Allow the playback to start before the end of the download.
            return this.ConversionPreset.OutputType == OutputType.Mp4 ? "-movflags +faststart" : string.Empty;
        }

        private VideoInformation ReadVideoInformation()
        {
            VideoInformation video = new VideoInformation
            {
                FileSize = new FileInfo(this.InputFilePath).Length,
                Framerate = 30,
            };

            // ffmpeg returns an error because there is no output file, but the description of the input file is complete.
            List<string> output = new List<string>();
            this.RunFFMPEG($"-i \"{this.InputFilePath}\"", output.Add);

            foreach (string line in output)
            {
                Match match = probeDurationRegex.Match(line);
                if (match.Success && video.Duration <= 0)
                {
                    video.Duration = ConversionJob_FFMPEG.ParseDuration(match);
                }

                match = probeVideoRegex.Match(line);
                if (match.Success && video.Width == 0 && !line.Contains("(attached pic)"))
                {
                    video.VideoCodec = match.Groups[1].Value;
                    video.HasCompatiblePixelFormat = probePixelFormatRegex.IsMatch(line);

                    match = probeResolutionRegex.Match(line);
                    if (match.Success)
                    {
                        video.Width = int.Parse(match.Groups[1].Value);
                        video.Height = int.Parse(match.Groups[2].Value);
                    }

                    match = probeFramerateRegex.Match(line);
                    if (match.Success && double.TryParse(match.Groups[1].Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double framerate) && framerate > 0)
                    {
                        video.Framerate = framerate;
                    }
                }

                match = probeAudioRegex.Match(line);
                if (match.Success && !video.HasAudio)
                {
                    video.HasAudio = true;
                    video.AudioCodec = match.Groups[1].Value;
                }
            }

            if (video.Duration <= 0 && video.Width > 0 && this.State != ConversionState.Failed)
            {
                // Some files don't contain their duration (screen recorded by a browser for example), read the whole file to find it.
                this.RunFFMPEG(
                    $"-i \"{this.InputFilePath}\" -map 0:V:0 -c copy -f null NUL",
                    line =>
                    {
                        Match match = probeTimeRegex.Match(line);
                        if (match.Success)
                        {
                            video.Duration = ConversionJob_FFMPEG.ParseDuration(match);
                        }
                    });
            }

            return video;
        }

        private static double ParseDuration(Match match)
        {
            return (int.Parse(match.Groups[1].Value) * 3600) + (int.Parse(match.Groups[2].Value) * 60) + double.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture);
        }

        private class VideoInformation
        {
            public long FileSize;
            public double Duration;
            public string VideoCodec;
            public bool HasCompatiblePixelFormat;
            public int Width;
            public int Height;
            public double Framerate;
            public bool HasAudio;
            public string AudioCodec;
        }
    }
}
