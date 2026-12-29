namespace FileConverter.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using System.Linq;
    using System.Text.RegularExpressions;
    using System.Threading;

    using FileConverter.ConversionJobs;
    using FileConverter.Engines;

    using Xunit;

    public class FfmpegTests
    {
        /// <summary>
        /// The commands of FfmpegCommands.txt come from the version 2.4.4: a preset should not give a different file after an upgrade. Each
        /// line contains the hardware acceleration, the output type, the modified setting and the command of a pass.
        /// </summary>
        [Fact]
        public void CommandsAreTheOnesOfThePreviousVersion()
        {
            List<string> differences = new List<string>();
            var expectations = File.ReadLines(Path.Combine(AppContext.BaseDirectory, "FfmpegCommands.txt"))
                .Where(line => line.Length > 0)
                .Select(line => line.Split('\t'))
                .GroupBy(parts => parts[0], parts => parts[1]);

            int count = 0;
            foreach (IGrouping<string, string> expectation in expectations)
            {
                string[] parts = expectation.Key.Split('|');
                ConversionPreset preset = new ConversionPreset("Test", Enum.Parse<OutputType>(parts[1]), "mp4");
                if (parts[2] == "Custom")
                {
                    preset.SetSettingsValue("EnableFFMPEGCustomCommand", "True");
                    preset.SetSettingsValue("FFMPEGCustomCommand", "-vf \"hue=s=0\" -b:a 96k");
                }
                else if (parts[2].Length > 0)
                {
                    string[] setting = parts[2].Split('=');
                    preset.SetSettingsValue(setting[0], setting[1]);
                }

                IEnumerable<string> commands = FfmpegCommands.Create(
                    preset,
                    Enum.Parse<HardwareAccelerationMode>(parts[0]),
                    @"C:\golden\in put.bin.mp4",
                    @"C:\golden\out put." + parts[1].ToLowerInvariant(),
                    "<palette>").Select(pass => pass.Arguments.Replace(FfmpegCommands.BaseArguments, "-n -progress pipe:1"));
                if (!commands.Select(Normalize).SequenceEqual(expectation.Select(Normalize)))
                {
                    differences.Add($"{expectation.Key}\n  expected: {string.Join("\n            ", expectation)}\n  actual:   {string.Join("\n            ", commands)}");
                }

                count++;
            }

            Assert.True(differences.Count == 0, string.Join("\n", differences));
            Assert.True(count > 400);
        }

        [Theory]
        [InlineData("UltraFast", "28", "-c:v h264_qsv -preset veryfast -global_quality 23")]
        [InlineData("VerySlow", "51", "-c:v h264_qsv -preset veryslow -global_quality 1")]
        public void EncodesWithIntel(string speed, string quality, string encoder)
        {
            ConversionPreset preset = new ConversionPreset("Test", OutputType.Mp4, "avi");
            preset.SetSettingsValue("VideoEncodingSpeed", speed);
            preset.SetSettingsValue("VideoQuality", quality);
            Assert.Contains(encoder, Assert.Single(FfmpegCommands.Create(preset, HardwareAccelerationMode.QSV, "a", "b", null)).Arguments);
        }

        [Fact]
        public void ReadsTheLog()
        {
            Assert.True(FfmpegProcess.TryParseDuration("[info]   Duration: 01:02:03.45, start: 0.000000, bitrate: 1 kb/s", out TimeSpan duration));
            Assert.Equal(new TimeSpan(0, 1, 2, 3, 450), duration);
            Assert.False(FfmpegProcess.TryParseDuration("[info]   Duration: N/A, bitrate: N/A", out _));

            Assert.True(FfmpegProcess.TryParseError("[aac @ 000001] [error] Invalid data", out string error, out bool isFatal));
            Assert.Equal(("[aac @ 000001] Invalid data", false), (error, isFatal));
            Assert.True(FfmpegProcess.TryParseError("[fatal] Exiting.", out _, out isFatal));
            Assert.True(isFatal);
            Assert.True(FfmpegProcess.TryParseError("[in#0/wav @ 000001] [warning] corrupt input packet in stream 0", out _, out _));
            Assert.False(FfmpegProcess.TryParseError("[aac @ 000001] [warning] An error?", out _, out _));
            Assert.False(FfmpegProcess.TryParseError("[info] Input #0, mp3, from '[fatal] song.mp3':", out _, out _));

            Assert.True(FfmpegProcess.TryParseProgress("out_time_us=1500000", out TimeSpan progress));
            Assert.Equal(TimeSpan.FromSeconds(1.5), progress);
            Assert.False(FfmpegProcess.TryParseProgress("out_time_us=N/A", out _));
            Assert.False(FfmpegProcess.TryParseProgress(null, out _));
        }

        [Theory]
        [InlineData(OutputType.Mp4, "mkv", null, null, true)]
        [InlineData(OutputType.Mkv, "ts", null, null, true)]
        [InlineData(OutputType.Mkv, "mp4", null, null, false)]
        [InlineData(OutputType.Mp4, "mp4", null, null, false)]
        [InlineData(OutputType.Mp4, "avi", null, null, false)]
        [InlineData(OutputType.Webm, "mkv", null, null, false)]
        [InlineData(OutputType.Mp4, "mkv", "VideoQuality", "20", false)]
        [InlineData(OutputType.Mp4, "mkv", "VideoScale", "0.5", false)]
        [InlineData(OutputType.Mp4, "mkv", "VideoRotation", "90", false)]
        [InlineData(OutputType.Mp4, "mkv", "EnableFFMPEGCustomCommand", "True", false)]
        public void CopiesOnlyTheUnmodifiedVideos(OutputType outputType, string extension, string setting, string value, bool expected)
        {
            ConversionPreset preset = new ConversionPreset("Test", outputType, extension);
            if (setting != null)
            {
                preset.SetSettingsValue(setting, value);
            }

            Assert.Equal(expected, FfmpegStreamCopy.IsUseful(preset, extension));
        }

        [Theory]
        [InlineData("h264 (High), yuv420p(progressive), 1920x1080", "aac (LC), 48000 Hz, stereo", "-c:v copy -c:a copy")]
        [InlineData("h264 (High), yuv420p(progressive), 1920x1080", "ac3, 48000 Hz, 5.1(side)", "-c:v copy -c:a aac -qscale:a 1")]
        [InlineData("h264 (High 10), yuv420p10le(progressive), 1920x1080", "aac (LC), 48000 Hz, stereo", null)]
        [InlineData("hevc (Main), yuv420p(tv), 1920x1080", "aac (LC), 48000 Hz, stereo", null)]
        public void CopiesOnlyTheStreamsSupportedEverywhere(string video, string audio, string expected)
        {
            string[] description =
            {
                "  Duration: 00:00:10.00, start: 0.000000, bitrate: 100 kb/s",
                $"  Stream #0:0(eng): Video: {video}, 30 fps (default)",
                $"  Stream #0:1(eng): Audio: {audio}, fltp (default)",
            };

            string blocker = FfmpegStreamCopy.Analyze(new ConversionPreset("Test", OutputType.Mp4, "mkv"), description, out string encoder, out TimeSpan duration);
            Assert.Equal(expected, encoder);
            Assert.Equal(expected == null, blocker != null);
            Assert.Equal(TimeSpan.FromSeconds(10), duration);
        }

        [Fact]
        public void CancelStopsAStuckFfmpeg()
        {
            using (TestFolder folder = new TestFolder())
            {
                ConversionPreset preset = new ConversionPreset("Test", OutputType.Mp3, "wav");
                string input = folder.Create("stuck.wav");
                ConversionJob job = new ConversionJob(preset, input, new ConverterFactory(new EngineOptions { FfmpegPath = TestFolder.StuckProgramPath }).Create(preset, input));
                job.Prepare();
                Thread thread = new Thread(job.Convert);
                thread.Start();
                Assert.True(SpinWait.SpinUntil(() => job.State == ConversionState.InProgress, TimeSpan.FromSeconds(30)));
                Thread.Sleep(500);

                job.CancelCommand.Execute(null);

                Assert.True(thread.Join(TimeSpan.FromSeconds(20)));
                Assert.Equal((ConversionState.Failed, Properties.Resources.ErrorCanceled), (job.State, job.ErrorMessage));
            }
        }

        private static string Normalize(string command) => Regex.Replace(command, " +", " ");
    }
}
