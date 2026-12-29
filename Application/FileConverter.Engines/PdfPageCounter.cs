// <copyright file="PdfPageCounter.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.Engines
{
    using System;
    using System.Diagnostics;
    using System.IO;
    using System.Text.RegularExpressions;
    using System.Threading.Tasks;

    using ImageMagick;

    using Debug = FileConverter.Diagnostics.Debug;

    /// <summary>
    /// Counts the pages of the pdf documents.
    /// </summary>
    internal sealed class PdfPageCounter
    {
        private readonly EngineOptions options;

        public PdfPageCounter(EngineOptions options)
        {
            this.options = options;

            // Also used by ImageMagick to read the pages.
            MagickNET.SetGhostscriptDirectory(Path.GetDirectoryName(options.GhostscriptPath));
        }

        public int Count(string path)
        {
            try
            {
                return this.AskGhostscript(path);
            }
            catch (Exception exception) when (!(exception is TimeoutException))
            {
                Debug.Log($"Can't get the page count, render the document instead: {exception.Message}");
            }

            using (MagickImageCollection images = new MagickImageCollection())
            {
                images.Read(path);
                return images.Count;
            }
        }

        /// <summary>
        /// A lot faster than rendering all the pages to count them.
        /// </summary>
        private int AskGhostscript(string pdfPath)
        {
            string path = pdfPath.Replace('\\', '/');
            ProcessStartInfo startInfo = new ProcessStartInfo(this.options.GhostscriptPath)
            {
                Arguments = $"-q -dNODISPLAY -dBATCH -dNOPAUSE \"--permit-file-read={path}\" \"-sPdfPath={path}\" -c \"PdfPath (r) file runpdfbegin (PageCount:) print pdfpagecount = quit\"",
                CreateNoWindow = true,
                RedirectStandardOutput = true
            };

            using (Process process = Process.Start(startInfo))
            {
                Task<string> outputTask = process.StandardOutput.ReadToEndAsync();
                if (!process.WaitForExit(this.options.GhostscriptTimeout))
                {
                    try
                    {
                        process.Kill();
                    }
                    catch (Exception exception)
                    {
                        Debug.Log($"Can't stop Ghostscript: {exception.Message}");
                    }

                    // Rendering the document would probably be stuck too.
                    throw new TimeoutException($"Ghostscript can't count the pages of '{pdfPath}' in {this.options.GhostscriptTimeout.TotalSeconds}s.");
                }

                string output = outputTask.Result;
                Match match = Regex.Match(output, @"PageCount:(\d+)");
                if (process.ExitCode != 0 || !match.Success || !int.TryParse(match.Groups[1].Value, out int count) || count <= 0)
                {
                    throw new InvalidDataException($"Ghostscript exit code: {process.ExitCode}, output: {output}");
                }

                return count;
            }
        }
    }
}
