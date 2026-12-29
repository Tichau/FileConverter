// <copyright file="WordConverter.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.Engines
{
    using System;

    using FileConverter.ConversionJobs;

    internal sealed class WordConverter : OfficeConverter
    {
        // Values of the enumerations of Word.
        private const int AlertsNone = 0;
        private const int DoNotSaveChanges = 0;
        private const int ExportFormatPdf = 17;
        private const int ExportOptimizeForPrint = 0;
        private const int ExportAllDocument = 0;
        private const int ExportDocumentContent = 0;
        private const int ExportCreateHeadingBookmarks = 1;
        private const int StatisticPages = 2;

        private dynamic application;
        private dynamic document;

        public WordConverter(ConversionPreset preset, IConverterFactory factory) : base(preset, factory, OfficeApplication.Word)
        {
        }

        protected override int CountPages(string inputPath)
        {
            this.Open(inputPath);
            return this.document.ComputeStatistics(StatisticPages);
        }

        protected override void ExportToPdf(string inputPath, string pdfPath)
        {
            this.Open(inputPath);
            this.document.Activate();
            this.document.ExportAsFixedFormat(
                pdfPath,
                ExportFormatPdf,
                false, // Open after export.
                ExportOptimizeForPrint,
                ExportAllDocument,
                1, // From, ignored.
                1, // To, ignored.
                ExportDocumentContent,
                true, // Include the properties.
                true, // Keep the rights management.
                ExportCreateHeadingBookmarks,
                true); // Structure tags.
        }

        protected override void CloseApplication()
        {
            if (this.application == null)
            {
                return;
            }

            OfficeInterop.Try("close the Word document", () => this.document?.Close(DoNotSaveChanges));
            OfficeInterop.Try("quit Word", () => this.application.Quit(DoNotSaveChanges));
            this.document = null;
            OfficeInterop.Release(this.application);
            this.application = null;
        }

        private void Open(string inputPath)
        {
            if (this.document != null)
            {
                return;
            }

            // Keep the application first, to be able to quit it if one of the settings is refused.
            this.application = OfficeInterop.CreateApplication(OfficeApplication.Word);
            this.application.Visible = false;
            this.application.DisplayAlerts = AlertsNone;
            this.document = this.application.Documents.Open(inputPath, Type.Missing, true); // Read only.
        }
    }
}
