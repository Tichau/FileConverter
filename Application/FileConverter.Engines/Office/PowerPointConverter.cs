// <copyright file="PowerPointConverter.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.Engines
{
    using System;
    using System.Diagnostics;
    using System.Threading;

    using FileConverter.ConversionJobs;

    using Debug = FileConverter.Diagnostics.Debug;

    internal sealed class PowerPointConverter : OfficeConverter
    {
        // Value of PpSaveAsFileType.
        private const int SaveAsPdf = 32;

        // PowerPoint is a single instance application: every conversion shares the same process, potentially with the user.
        private static readonly object PowerPointLock = new object();
        private static int activeApplicationCount;

        private dynamic application;
        private dynamic document;

        public PowerPointConverter(ConversionPreset preset, IConverterFactory factory) : base(preset, factory, OfficeApplication.PowerPoint)
        {
        }

        protected override int CountPages(string inputPath)
        {
            lock (PowerPointLock)
            {
                this.Open(inputPath);
                return this.document.Slides.Count;
            }
        }

        protected override void ExportToPdf(string inputPath, string pdfPath)
        {
            lock (PowerPointLock)
            {
                this.Open(inputPath);

                // Don't use ExportAsFixedFormat: when it is called by its name, PowerPoint rejects its optional PrintRange parameter with a
                // "Type mismatch" error.
                this.document.SaveAs(pdfPath, SaveAsPdf);
            }
        }

        protected override void CloseApplication()
        {
            if (this.application == null)
            {
                return;
            }

            lock (PowerPointLock)
            {
                activeApplicationCount--;
                OfficeInterop.Try("close the PowerPoint document", () => this.document?.Close());
                this.document = null;

                bool hasQuit = false;
                OfficeInterop.Try("quit PowerPoint", () =>
                {
                    // Don't close PowerPoint if it is used by another conversion or by the user (it is only visible when the user opened it).
                    if (activeApplicationCount == 0 && this.application.Presentations.Count == 0 && this.application.Visible != OfficeInterop.True)
                    {
                        hasQuit = true;
                        this.application.Quit();
                    }
                });

                OfficeInterop.Release(this.application);
                this.application = null;
                if (hasQuit)
                {
                    WaitForPowerPointExit();
                }
            }
        }

        /// <summary>
        /// Wait the end of the PowerPoint process, otherwise the next conversion could use an instance that is exiting.
        /// </summary>
        private static void WaitForPowerPointExit()
        {
            int sessionId = Process.GetCurrentProcess().SessionId;
            for (int retry = 0; retry < 50; retry++)
            {
                if (!Array.Exists(Process.GetProcessesByName("POWERPNT"), process => process.SessionId == sessionId))
                {
                    return;
                }

                Thread.Sleep(100);
            }

            Debug.Log("PowerPoint is still running.");
        }

        private void Open(string inputPath)
        {
            if (this.document != null)
            {
                return;
            }

            this.application = OfficeInterop.CreateApplication(OfficeApplication.PowerPoint);
            activeApplicationCount++;
            this.document = this.application.Presentations.Open(inputPath, OfficeInterop.True, OfficeInterop.False, OfficeInterop.False); // Read only, titled, without window.
        }
    }
}
