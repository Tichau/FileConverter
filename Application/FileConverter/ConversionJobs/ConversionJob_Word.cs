// <copyright file="ConversionJob_Word.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.ConversionJobs
{
    using System;
    using System.IO;
    using System.Threading.Tasks;

    using FileConverter.Diagnostics;

    public class ConversionJob_Word : ConversionJob_Office
    {
        private dynamic document;
        private dynamic application;

        private string intermediateFilePath = string.Empty;
        private ConversionJob pdf2ImageConversionJob = null;

        public ConversionJob_Word() : base()
        {
        }

        public ConversionJob_Word(ConversionPreset conversionPreset, string inputFilePath) : base(conversionPreset, inputFilePath)
        {
        }

        protected override ApplicationName Application => ApplicationName.Word;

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

            int pagesCount = this.document.ComputeStatistics(OfficeInterop.WordStatisticPages);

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

            // Make this document the active document.
            this.document.Activate();

            this.UserState = Properties.Resources.ConversionStateConversion;

            Debug.Log("Convert word document to pdf.");
            this.document.ExportAsFixedFormat(this.intermediateFilePath, 
                OfficeInterop.WordExportFormatPdf, 
                false, 
                OfficeInterop.WordExportOptimizeForPrint, 
                OfficeInterop.WordExportAllDocument, 
                1, 1, 
                OfficeInterop.WordExportDocumentContent, 
                true, 
                true, 
                OfficeInterop.WordExportCreateHeadingBookmarks, 
                true);

            Debug.Log($"Close word document '{this.InputFilePath}'.");
            this.document.Close(OfficeInterop.WordDoNotSaveChanges);
            this.document = null;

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

            // Initialize word application.
            Debug.Log("Instantiate word application via interop.");
            // Keep the application first, to be able to quit it if one of the settings is refused.
            this.application = OfficeInterop.CreateApplication("Word");
            this.application.Visible = false;
            this.application.DisplayAlerts = OfficeInterop.WordAlertsNone;
        }

        protected override void ReleaseOfficeApplicationInstanceIfNeeded()
        {
            if (this.application == null)
            {
                return;
            }

            Diagnostics.Debug.Log("Quit word application via interop.");
            try
            {
                // The document is still opened when the conversion failed.
                this.document?.Close(OfficeInterop.WordDoNotSaveChanges);
            }
            catch (Exception exception)
            {
                Debug.Log($"Can't close word document: {exception}.");
            }

            // The application only ends when nothing references its document either.
            this.document = null;

            try
            {
                this.application.Quit(OfficeInterop.WordDoNotSaveChanges);
                OfficeInterop.Release(this.application);
            }
            catch (Exception exception)
            {
                Debug.Log($"Can't quit word application: {exception}.");
            }

            this.application = null;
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
                Debug.Log($"Load word document '{this.InputFilePath}'.");

                this.document = this.application.Documents.Open(this.InputFilePath, Type.Missing, true);
            }

            return this.document != null;
        }
    }
}
