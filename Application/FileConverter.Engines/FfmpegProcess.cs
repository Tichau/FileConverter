// <copyright file="FfmpegProcess.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.Engines
{
    using System;
    using System.ComponentModel;
    using System.Diagnostics;
    using System.Globalization;
    using System.Text;
    using System.Text.RegularExpressions;
    using System.Threading;

    using FileConverter.ConversionJobs;

    using Debug = FileConverter.Diagnostics.Debug;

    /// <summary>
    /// Executes ffmpeg.
    /// </summary>
    internal sealed class FfmpegProcess
    {
        private static readonly Regex DurationRegex = new Regex(@"Duration:\s*(\d+):(\d\d):(\d\d)\.(\d\d)");
        
        // "[aac @ 000001] [error] The message". The rest of the line can contain the name of a file, with the same words.
        private static readonly Regex LevelRegex = new Regex(@"^((?:\[[^\]]* @ [^\]]*\] )*)\[(\w+)\] (.*)$");

        // Some damaged files only give a warning.
        private static readonly Regex DamageRegex = new Regex("corrupt|truncat|filesize and duration do not match", RegexOptions.IgnoreCase);

        private readonly string path;

        public FfmpegProcess(string path)
        {
            this.path = path;
        }

        /// <summary>
        /// Read the duration of a file, written by ffmpeg when it opens it.
        /// </summary>
        public static bool TryParseDuration(string line, out TimeSpan duration)
        {
            Match match = DurationRegex.Match(line);
            duration = !match.Success ? TimeSpan.Zero :
                new TimeSpan(0, int.Parse(match.Groups[1].Value), int.Parse(match.Groups[2].Value), int.Parse(match.Groups[3].Value), int.Parse(match.Groups[4].Value) * 10);
            return match.Success;
        }

        /// <summary>
        /// Get the message of an error. Only with <see cref="FfmpegCommands.BaseArguments"/>, that adds the level of each line.
        /// </summary>
        /// <param name="line">A line of the log.</param>
        /// <param name="message">The line without its level, or null.</param>
        /// <param name="isFatal">True if ffmpeg stops. Its exit code can be 0 anyway.</param>
        public static bool TryParseError(string line, out string message, out bool isFatal)
        {
            Match match = LevelRegex.Match(line);
            string level = match.Groups[2].Value;
            isFatal = level is "fatal" or "panic";
            bool isError = isFatal || level == "error" || (level == "warning" && DamageRegex.IsMatch(match.Groups[3].Value));
            message = isError ? match.Groups[1].Value + match.Groups[3].Value : null;
            return isError;
        }

        /// <summary>
        /// Execute ffmpeg until its end, or until the cancellation that stops it.
        /// </summary>
        /// <param name="arguments">The command line.</param>
        /// <param name="cancellationToken">The cancellation.</param>
        /// <param name="onOutput">Receives each line of the log.</param>
        /// <param name="onProgress">Receives the duration already converted, from another thread.</param>
        /// <returns>The exit code: 0 when the conversion succeeded.</returns>
        public int Run(string arguments, CancellationToken cancellationToken, Action<string> onOutput, Action<TimeSpan> onProgress = null)
        {
            Debug.Log($"Execute command: {this.path} {arguments}.");
            ProcessStartInfo startInfo = new ProcessStartInfo(this.path, arguments)
            {
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardErrorEncoding = Encoding.UTF8,
            };

            using (Process process = Start(startInfo))
            using (cancellationToken.Register(() => Kill(process)))
            {
                process.OutputDataReceived += (sender, eventArgs) =>
                {
                    if (onProgress != null && TryParseProgress(eventArgs.Data, out TimeSpan duration))
                    {
                        onProgress(duration);
                    }
                };
                process.BeginOutputReadLine();

                string line;
                while ((line = process.StandardError.ReadLine()) != null)
                {
                    Debug.Log($"ffmpeg output: {line}");
                    onOutput(line);
                }

                process.WaitForExit();
                cancellationToken.ThrowIfCancellationRequested();
                return process.ExitCode;
            }
        }

        internal static bool TryParseProgress(string line, out TimeSpan duration)
        {
            const string Key = "out_time_us=";
            duration = TimeSpan.Zero;
            if (line == null || !line.StartsWith(Key, StringComparison.Ordinal) ||
                !long.TryParse(line.AsSpan(Key.Length), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long microseconds) || microseconds < 0)
            {
                // The value is not available before the first frame.
                return false;
            }

            duration = TimeSpan.FromMicroseconds(microseconds);
            return true;
        }

        private static Process Start(ProcessStartInfo startInfo)
        {
            try
            {
                return Process.Start(startInfo);
            }
            catch (Win32Exception exception)
            {
                Debug.Log(exception.ToString());
                throw new ConversionException(Properties.Resources.ErrorFailedToLaunchFFMPEG);
            }
        }

        private static void Kill(Process process)
        {
            try
            {
                process.Kill();
            }
            catch (Exception exception) when (exception is InvalidOperationException || exception is Win32Exception)
            {
                // It has just ended.
                Debug.Log($"Can't stop ffmpeg: {exception.Message}");
            }
        }
    }
}
