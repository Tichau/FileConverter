// <copyright file="OfficeConverter.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.Engines
{
    using System;
    using System.IO;

    using FileConverter.ConversionJobs;
    using FileConverter.Diagnostics;

    /// <summary>
    /// Exports a document to pdf with an Office application, then converts the pages to images if needed.
    /// </summary>
    internal abstract class OfficeConverter : IConverter
    {
        private readonly ConversionPreset preset;
        private readonly IConverterFactory factory;
        private readonly OfficeApplication application;

        // Kept from the count of the pages to the conversion, when the document had to be exported to know it.
        private TemporaryFile exportedPdf;

        protected OfficeConverter(ConversionPreset preset, IConverterFactory factory, OfficeApplication application)
        {
            this.preset = preset;
            this.factory = factory;
            this.application = application;
        }

        public ConversionJobCategory Category => ConversionJobCategory.Heavy;

        // Nothing can stop an Office application during an export.
        public bool CanCancel => false;

        // The number of images depends on the number of pages, that only the Office application knows.
        public bool IsPreparationSlow => this.preset.OutputType != OutputType.Pdf;

        public bool CanRemoveInput => true;

        public int CountOutputFiles(string inputPath)
        {
            this.CheckApplication();
            return this.preset.OutputType == OutputType.Pdf ? 1 : this.CountPages(inputPath);
        }

        public void Convert(ConversionContext context)
        {
            this.CheckApplication();
            if (this.preset.OutputType == OutputType.Pdf)
            {
                context.Progress.SetStatus(Properties.Resources.ConversionStateReadDocument);
                this.Export(context.InputPath, context.OutputPath);
                return;
            }

            int exportStepCount = 0;
            if (this.exportedPdf == null)
            {
                exportStepCount = 1;
                context.Progress.SetStepCount(2);
                context.Progress.SetStatus(Properties.Resources.ConversionStateReadDocument);
                this.ExportToTemporaryPdf(context.InputPath);
            }

            Debug.Log("Convert pdf to images.");
            using (IConverter converter = this.factory.Create(this.preset, this.exportedPdf.Path))
            {
                converter.Convert(context.CreatePart(this.exportedPdf.Path, context.OutputPaths, exportStepCount));
            }
        }

        public void Dispose()
        {
            this.CloseApplication();
            this.exportedPdf?.Dispose();
        }

        /// <summary>
        /// Count the pages of the document. It can stay open: the same document will then be exported.
        /// </summary>
        protected abstract int CountPages(string inputPath);

        /// <summary>
        /// Export the document, opened by <see cref="CountPages"/> or not.
        /// </summary>
        protected abstract void ExportToPdf(string inputPath, string pdfPath);

        /// <summary>
        /// Close the document and the application, if they are open.
        /// </summary>
        protected abstract void CloseApplication();

        /// <returns>The path of the pdf, deleted at the end of the conversion.</returns>
        protected string ExportToTemporaryPdf(string inputPath)
        {
            TemporaryFile pdf = new TemporaryFile(Path.GetFileNameWithoutExtension(inputPath) + ".pdf");
            try
            {
                this.Export(inputPath, pdf.Path);
            }
            catch
            {
                pdf.Dispose();
                throw;
            }

            this.exportedPdf = pdf;
            return pdf.Path;
        }

        private void Export(string inputPath, string pdfPath)
        {
            Debug.Log($"Export {this.application} document '{inputPath}' to pdf.");
            this.ExportToPdf(inputPath, pdfPath);

            // The conversion of the pages can be long, and doesn't need it.
            this.CloseApplication();
            if (!File.Exists(pdfPath))
            {
                throw new ConversionException(Properties.Resources.ErrorCantFindOutputFiles);
            }
        }

        private void CheckApplication()
        {
            if (OfficeInterop.IsInstalled(this.application))
            {
                return;
            }

            throw new ConversionException(this.application switch
            {
                OfficeApplication.Word => Properties.Resources.ErrorMicrosoftWordIsNotAvailable,
                OfficeApplication.PowerPoint => Properties.Resources.ErrorMicrosoftPowerPointIsNotAvailable,
                OfficeApplication.Excel => Properties.Resources.ErrorMicrosoftExcelIsNotAvailable,
                _ => Properties.Resources.ErrorMicrosoftOfficeIsNotAvailable,
            });
        }
    }
}
