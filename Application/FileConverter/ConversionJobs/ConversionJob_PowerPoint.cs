// <copyright file="ConversionJob_PowerPoint.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.ConversionJobs
{
    using System;
    using System.IO;
    using System.Threading.Tasks;

    using FileConverter.Diagnostics;

    public class ConversionJob_PowerPoint : ConversionJob_Office
    {
        // PowerPoint is a single instance application: every job shares the same process, potentially with the user.
        private static readonly object PowerPointLock = new object();
        private static int activeApplicationCount = 0;

        private dynamic document;
        private dynamic application;

        private string intermediateFilePath = string.Empty;
        private ConversionJob pdf2ImageConversionJob = null;

        public ConversionJob_PowerPoint() : base()
        {
        }

        public ConversionJob_PowerPoint(ConversionPreset conversionPreset, string inputFilePath) : base(conversionPreset, inputFilePath)
        {
        }

        protected override ApplicationName Application => ApplicationName.PowerPoint;

        public override ConversionJobCategory Category => ConversionJobCategory.Heavy;

        protected override bool IsCancelable() => false;

        protected override int GetOutputFilesCount()
        {
            if (this.ConversionPreset.OutputType == OutputType.Pdf)
            {
                return 1;
            }

            if (!this.TryLoadDocumentIfNecessary())
            {
                return 1;
            }

            int pagesCount = this.document.Slides.Count;
            return pagesCount;
        }

        protected override void Initialize()
        {
            base.Initialize();

            if (this.State == ConversionState.Failed)
            {
                return;
            }

            if (this.ConversionPreset == null)
            {
                throw new System.Exception("The conversion preset must be valid.");
            }

            // Initialize converters.
            if (this.ConversionPreset.OutputType == OutputType.Pdf)
            {
                this.intermediateFilePath = this.OutputFilePath;
            }
            else
            {
                // Generate intermediate file path.
                string fileName = Path.GetFileNameWithoutExtension(this.InputFilePath);
                this.intermediateFilePath = PathHelpers.ReserveTemporaryPath(fileName + ".pdf");

                ConversionPreset intermediatePreset = new ConversionPreset("Pdf to image", this.ConversionPreset, "pdf");
                this.pdf2ImageConversionJob = ConversionJobFactory.Create(intermediatePreset, this.intermediateFilePath);
                this.pdf2ImageConversionJob.PrepareConversion(this.OutputFilePaths);

                // Export the document to pdf, then convert the pages.
                this.StepCount = 2;
            }
        }

        protected override void Convert()
        {
            if (this.ConversionPreset == null)
            {
                throw new System.Exception("The conversion preset must be valid.");
            }

            this.UserState = Properties.Resources.ConversionStateReadDocument;

            if (!this.TryLoadDocumentIfNecessary())
            {
                this.ConversionFailed(Properties.Resources.ErrorUnableToUseMicrosoftOffice);
                return;
            }

            this.UserState = Properties.Resources.ConversionStateConversion;

            Debug.Log("Convert PowerPoint document to pdf.");
            lock (PowerPointLock)
            {
                // Don't use ExportAsFixedFormat: it would be called through late binding, and PowerPoint then rejects its
                // optional PrintRange parameter with a "Type mismatch" error.
                this.document.SaveAs(this.intermediateFilePath, OfficeInterop.PowerPointSaveAsPdf);

                Debug.Log($"Close PowerPoint document '{this.InputFilePath}'.");
                this.document.Close();
                this.document = null;
            }

            this.ReleaseOfficeApplicationInstanceIfNeeded();
            
            if (this.pdf2ImageConversionJob != null)
            {
                if (!System.IO.File.Exists(this.intermediateFilePath))
                {
                    this.ConversionFailed(Properties.Resources.ErrorCantFindOutputFiles);
                    return;
                }

                Task updateProgress = this.UpdateProgress();

                Debug.Log("Convert pdf to images.");

                this.pdf2ImageConversionJob.StartConversion();

                if (this.pdf2ImageConversionJob.State != ConversionState.Done)
                {
                    this.ConversionFailed(this.pdf2ImageConversionJob.ErrorMessage);
                    return;
                }

                if (!string.IsNullOrEmpty(this.intermediateFilePath))
                {
                    Debug.Log($"Delete intermediate file {this.intermediateFilePath}.");

                    File.Delete(this.intermediateFilePath);
                }

                updateProgress.Wait();
            }
        }

        protected override void InitializeOfficeApplicationInstanceIfNecessary()
        {
            if (this.application != null)
            {
                return;
            }

            // Initialize PowerPoint application.
            Debug.Log("Instantiate PowerPoint application via interop.");
            lock (PowerPointLock)
            {
                this.application = OfficeInterop.CreateApplication("PowerPoint");
                activeApplicationCount++;
            }
        }

        protected override void ReleaseOfficeApplicationInstanceIfNeeded()
        {
            if (this.application == null)
            {
                return;
            }

            lock (PowerPointLock)
            {
                activeApplicationCount--;
                bool hasQuit = false;

                try
                {
                    // The document is still opened when the conversion failed.
                    this.document?.Close();
                }
                catch (Exception exception)
                {
                    Debug.Log($"Can't close PowerPoint document: {exception}.");
                }

                // The application only ends when nothing references its document either.
                this.document = null;

                try
                {
                    // Don't close PowerPoint if it is used by another job or by the user (it is only visible when the user opened it).
                    if (activeApplicationCount == 0 &&
                        this.application.Presentations.Count == 0 &&
                        this.application.Visible != OfficeInterop.True)
                    {
                        hasQuit = true;
                        Debug.Log("Quit PowerPoint application via interop.");
                        this.application.Quit();
                    }

                    OfficeInterop.Release(this.application);

                    if (hasQuit)
                    {
                        WaitForPowerPointExit();
                    }
                }
                catch (Exception exception)
                {
                    Debug.Log($"Can't release PowerPoint application: {exception}.");
                }

                this.application = null;
            }
        }

        /// <summary>
        /// Wait the end of the PowerPoint process, otherwise the next job could use an instance that is exiting.
        /// </summary>
        private static void WaitForPowerPointExit()
        {
            int sessionId = System.Diagnostics.Process.GetCurrentProcess().SessionId;
            for (int retry = 0; retry < 50; retry++)
            {
                if (!Array.Exists(System.Diagnostics.Process.GetProcessesByName("POWERPNT"), process => process.SessionId == sessionId))
                {
                    return;
                }

                System.Threading.Thread.Sleep(100);
            }

            Debug.Log("PowerPoint is still running.");
        }

        private async Task UpdateProgress()
        {
            while (this.pdf2ImageConversionJob.State != ConversionState.Done &&
                   this.pdf2ImageConversionJob.State != ConversionState.Failed)
            {
                if (this.pdf2ImageConversionJob.State == ConversionState.InProgress)
                {
                    this.CopyProgress(this.pdf2ImageConversionJob, 1);
                    this.UserState = this.pdf2ImageConversionJob.UserState;
                }

                await Task.Delay(40);
            }
        }
        
        private bool TryLoadDocumentIfNecessary()
        {
            try
            {
                this.InitializeOfficeApplicationInstanceIfNecessary();
            }
            catch (Exception exception)
            {
                Debug.Log(exception.ToString());
                Debug.Log("Failed to initialize office application.");
            }

            if (this.application == null)
            {
                return false;
            }

            if (this.document == null)
            {
                Debug.Log($"Load PowerPoint document '{this.InputFilePath}'.");

                lock (PowerPointLock)
                {
                    this.document = this.application.Presentations.Open(this.InputFilePath, OfficeInterop.True, OfficeInterop.False, OfficeInterop.False);
                }
            }

            return this.document != null;
        }
    }
}
