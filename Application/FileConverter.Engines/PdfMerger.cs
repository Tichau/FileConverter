// <copyright file="PdfMerger.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.Engines
{
    using System;
    using System.IO;
    using System.Linq;
    using System.Threading;

    using FileConverter.ConversionJobs;
    using PdfSharp.Pdf;
    using PdfSharp.Pdf.Advanced;
    using PdfSharp.Pdf.IO;

    using Debug = FileConverter.Diagnostics.Debug;

    /// <summary>
    /// Merges pdf documents. Their pages are copied, not rendered: the text can still be selected.
    /// </summary>
    internal sealed class PdfMerger : IConverter
    {
        private const string GroupKey = "/MergedPageGroup";

        private readonly ConversionPreset preset;
        private readonly int pageMultiple;

        public PdfMerger(ConversionPreset preset)
        {
            this.preset = preset;
            this.pageMultiple = preset.GetSettingsValue<PdfMergeMode>(ConversionPreset.ConversionSettingKeys.PdfMerge) switch
            {
                PdfMergeMode.NoBlankPage => 1,
                PdfMergeMode.MultipleOf2 => 2,
                PdfMergeMode.MultipleOf4 => 4,
                PdfMergeMode.MultipleOf8 => 8,
                _ => throw new ArgumentException("This preset doesn't merge the files.", nameof(preset)),
            };
        }

        public ConversionJobCategory Category => ConversionJobCategory.Default;

        public bool CanCancel => true;

        public bool IsPreparationSlow => false;

        // They can be archived but never deleted: the merged document doesn't contain everything (bookmarks, attachments...).
        public bool CanRemoveInput => this.preset.InputPostConversionAction != InputPostConversionAction.Delete;

        public int CountOutputFiles(string inputPath) => 1;

        public void Convert(ConversionContext context)
        {
            int count = context.InputPaths.Count;
            if (count < 2)
            {
                throw new ConversionException(Properties.Resources.ErrorMergeNeedsSeveralFiles);
            }

            foreach (string path in context.InputPaths)
            {
                if (Formats.GetExtension(path) != "pdf")
                {
                    throw new ConversionException(string.Format(Properties.Resources.ErrorMergeOnlyPdf, Path.GetFileName(path)));
                }
            }

            using (PdfDocument output = new PdfDocument())
            {
                // Otherwise the library adds an RGB transparency group to every page.
                output.Options.ColorMode = PdfColorMode.Undefined;
                for (int index = 0; index < count; index++)
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    context.Progress.Report((float)index / count, $"{index + 1} / {count}");

                    // Outside of AddDocument, to keep the message of the system when the file is not available.
                    using (FileStream input = File.OpenRead(context.InputPaths[index]))
                    {
                        AddDocument(output, input, index < count - 1 ? this.pageMultiple : 1, context.CancellationToken);
                    }
                }

                context.CancellationToken.ThrowIfCancellationRequested();
                output.Save(context.OutputPath);
            }
        }

        public void Dispose()
        {
        }

        private static void AddDocument(PdfDocument output, FileStream input, int pageMultiple, CancellationToken cancellationToken)
        {
            string name = Path.GetFileName(input.Name);
            bool isProtected = false;
            try
            {
                using (PdfDocument document = PdfReader.Open(input, null, PdfDocumentOpenMode.Import, arguments =>
                {
                    isProtected = true;
                    arguments.Abort = true;
                }))
                {
                    if (document.PageCount == 0)
                    {
                        throw new InvalidDataException("The document has no page.");
                    }

                    if (!document.SecuritySettings.PermitAssembleDocument)
                    {
                        throw new ConversionException(string.Format(Properties.Resources.ErrorPdfRestricted, name));
                    }

                    if (HasHiddenLayers(document))
                    {
                        // Their visibility is not in the pages: they would be displayed in the merged document.
                        throw new ConversionException(string.Format(Properties.Resources.ErrorPdfHiddenLayers, name));
                    }

                    PutGroupsInResources(document);

                    PdfPage lastPage = null;
                    for (int index = 0; index < document.PageCount; index++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        PdfPage page = document.Pages[index];
                        if (page.Elements["/Rotate"] is PdfReference)
                        {
                            // Not supported by AddPage.
                            page.Elements.SetInteger("/Rotate", page.Elements.GetInteger("/Rotate"));
                        }

                        lastPage = output.AddPage(page);
                        TakeGroupFromResources(lastPage, index);
                        CopyScale(page, lastPage);
                    }

                    int blankPageCount = (pageMultiple - (document.PageCount % pageMultiple)) % pageMultiple;
                    for (int index = 0; index < blankPageCount; index++)
                    {
                        AddBlankPage(output, lastPage);
                    }
                }
            }
            catch (Exception exception) when (!(exception is ConversionException || exception is OperationCanceledException))
            {
                // The library uses all kinds of exceptions for the documents that it can't read.
                Debug.Log($"Can't merge '{input.Name}': {exception}");
                string message = isProtected ? Properties.Resources.ErrorPdfProtected : Properties.Resources.ErrorPdfUnreadable;
                throw new ConversionException(string.Format(message, name));
            }
        }

        private static bool HasHiddenLayers(PdfDocument document)
        {
            PdfDictionary properties = document.Internals.Catalog.Elements.GetDictionary("/OCProperties");
            PdfDictionary configuration = properties?.Elements.GetDictionary("/D");
            if (configuration == null)
            {
                return false;
            }

            if (configuration.Elements.GetArray("/OFF")?.Elements.Count > 0 || configuration.Elements.GetName("/BaseState") == "/OFF")
            {
                return true;
            }

            // Some layers are only visible on the screen, or only printed.
            PdfArray layers = properties.Elements.GetArray("/OCGs");
            return configuration.Elements.GetArray("/AS")?.Elements.Count > 0 && layers != null &&
                   Enumerable.Range(0, layers.Elements.Count).Select(index => layers.Elements.GetDictionary(index)?.Elements.GetDictionary("/Usage")).Any(usage =>
                       usage?.Elements.GetDictionary("/View")?.Elements.GetName("/ViewState") == "/OFF" ||
                       usage?.Elements.GetDictionary("/Print")?.Elements.GetName("/PrintState") == "/OFF");
        }

        /// <summary>
        /// The library ignores the transparency group of the pages, that contains the color space used to blend their content. But it copies
        /// everything in their resources, so put the groups there. Before the copy of the first page, because the resources can be shared.
        /// </summary>
        private static void PutGroupsInResources(PdfDocument document)
        {
            for (int index = 0; index < document.PageCount; index++)
            {
                PdfPage page = document.Pages[index];
                PdfItem group = page.Elements["/Group"];
                if (group != null)
                {
                    page.Resources.Elements[GroupKey + index] = group is PdfReference ? group : group.Clone();
                }
            }
        }

        private static void TakeGroupFromResources(PdfPage page, int index)
        {
            PdfDictionary resources = page.Elements.GetDictionary("/Resources");
            PdfItem group = resources?.Elements[GroupKey + index];
            if (group != null)
            {
                resources.Elements.Remove(GroupKey + index);
                page.Elements["/Group"] = group;
            }
        }

        /// <summary>
        /// The size of the units of a page, only used by the very large ones. The library ignores it.
        /// </summary>
        private static void CopyScale(PdfPage source, PdfPage destination)
        {
            if (source.Elements.ContainsKey("/UserUnit"))
            {
                destination.Elements.SetReal("/UserUnit", source.Elements.GetReal("/UserUnit"));
            }
        }

        /// <summary>
        /// With the same size and the same orientation as another page.
        /// </summary>
        private static void AddBlankPage(PdfDocument output, PdfPage model)
        {
            PdfPage page = output.AddPage();
            page.MediaBox = model.MediaBox;
            if (model.Elements.ContainsKey("/CropBox"))
            {
                page.CropBox = model.CropBox;
            }

            page.Rotate = model.Rotate;
            CopyScale(model, page);
        }
    }
}
