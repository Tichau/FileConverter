// <copyright file="ConversionJob_Excel.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.ConversionJobs
{
    using System;
    using System.IO;
    using System.Threading.Tasks;

    using FileConverter.Diagnostics;

    public class ConversionJob_Excel : ConversionJob_Office
    {
        private dynamic document;
        private dynamic application;

        private string intermediateFilePath = string.Empty;
        private ConversionJob pdf2ImageConversionJob = null;
        private bool isPdfExported = false;

        public ConversionJob_Excel() : base()
        {
        }

        public ConversionJob_Excel(ConversionPreset conversionPreset, string inputFilePath) : base(conversionPreset, inputFilePath)
        {
        }

        protected override ApplicationName Application => ApplicationName.Excel;

        public override ConversionJobCategory Category => ConversionJobCategory.Heavy;

        protected override bool IsCancelable() => false;

        protected override int GetOutputFilesCount()
        {
            if (this.ConversionPreset.OutputType == OutputType.Pdf)
            {
                return 1;
            }

            // Excel can't tell reliably how many pages will be printed (hidden or empty sheets, charts...), so export the
            // intermediate pdf now and count its pages.
            try
            {
                if (!this.TryLoadDocumentIfNecessary())
                {
                    return 1;
                }

                this.intermediateFilePath = this.GenerateIntermediateFilePath();
                this.ExportToPdf();

                return ConversionJob_ImageMagick.GetPdfPageCount(this.intermediateFilePath);
            }
            catch (Exception exception)
            {
                // The export will be tried again during the conversion, that will report the error.
                Debug.Log($"Can't count the pages of '{this.InputFilePath}': {exception}");
                this.isPdfExported = false;
                this.DeleteIntermediateFile();
                return 1;
            }
        }

        protected override void OnConversionFailed()
        {
            base.OnConversionFailed();

            // The pdf is an intermediate file only when the output is an image.
            if (this.ConversionPreset.OutputType != OutputType.Pdf)
            {
                this.DeleteIntermediateFile();
            }
        }

        private void DeleteIntermediateFile()
        {
            if (string.IsNullOrEmpty(this.intermediateFilePath))
            {
                return;
            }

            try
            {
                File.Delete(this.intermediateFilePath);
            }
            catch (Exception exception)
            {
                Debug.Log($"Can't delete intermediate file '{this.intermediateFilePath}': {exception}.");
            }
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
                if (!this.isPdfExported)
                {
                    this.intermediateFilePath = this.GenerateIntermediateFilePath();
                }

                ConversionPreset intermediatePreset = new ConversionPreset("Pdf to image", this.ConversionPreset, "pdf");
                this.pdf2ImageConversionJob = ConversionJobFactory.Create(intermediatePreset, this.intermediateFilePath);
                this.pdf2ImageConversionJob.PrepareConversion(this.OutputFilePaths);

                // Export the document to pdf (generally done to count the pages), then convert the pages.
                this.StepCount = this.isPdfExported ? 1 : 2;
            }
        }

        protected override void Convert()
        {
            if (this.ConversionPreset == null)
            {
                throw new System.Exception("The conversion preset must be valid.");
            }

            if (!this.isPdfExported)
            {
                this.UserState = Properties.Resources.ConversionStateReadDocument;

                if (!this.TryLoadDocumentIfNecessary())
                {
                    this.ConversionFailed(Properties.Resources.ErrorUnableToUseMicrosoftOffice);
                    return;
                }

                this.UserState = Properties.Resources.ConversionStateConversion;

                this.ExportToPdf();
            }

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

            // Initialize excel application.
            Diagnostics.Debug.Log("Instantiate excel application via interop.");
            // Keep the application first, to be able to quit it if one of the settings is refused.
            this.application = OfficeInterop.CreateApplication("Excel");
            this.application.Visible = false;
            this.application.DisplayAlerts = false;
        }

        protected override void ReleaseOfficeApplicationInstanceIfNeeded()
        {
            if (this.application == null)
            {
                return;
            }

            Diagnostics.Debug.Log("Quit excel application via interop.");
            try
            {
                // The document is still opened when the conversion failed.
                this.document?.Close(false);
            }
            catch (Exception exception)
            {
                Debug.Log($"Can't close excel document: {exception}.");
            }

            // The application only ends when nothing references its document either.
            this.document = null;

            try
            {
                this.application.Quit();
                OfficeInterop.Release(this.application);
            }
            catch (Exception exception)
            {
                Debug.Log($"Can't quit excel application: {exception}.");
            }

            this.application = null;
        }

        private string GenerateIntermediateFilePath()
        {
            string fileName = Path.GetFileNameWithoutExtension(this.InputFilePath);
            return PathHelpers.ReserveTemporaryPath(fileName + ".pdf");
        }

        private void ExportToPdf()
        {
            // Make this document the active document.
            this.document.Activate();

            Debug.Log("Convert excel document to pdf.");
            this.document.ExportAsFixedFormat(OfficeInterop.ExcelTypePdf, this.intermediateFilePath);

            Debug.Log($"Close excel document '{this.InputFilePath}'.");
            this.document.Close(false);
            this.document = null;

            this.ReleaseOfficeApplicationInstanceIfNeeded();

            this.isPdfExported = true;
        }

        private async Task UpdateProgress()
        {
            while (this.pdf2ImageConversionJob.State != ConversionState.Done &&
                   this.pdf2ImageConversionJob.State != ConversionState.Failed)
            {
                if (this.pdf2ImageConversionJob.State == ConversionState.InProgress)
                {
                    this.CopyProgress(this.pdf2ImageConversionJob, this.StepCount - 1);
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
                Debug.Log($"Load excel document '{this.InputFilePath}'.");

                this.document = this.application.Workbooks.Open(this.InputFilePath, Type.Missing, true);
            }

            return this.document != null;
        }
    }
}
