namespace FileConverter.Tests
{
    using System;
    using System.IO;
    using System.Linq;

    using FileConverter.ConversionJobs;
    using FileConverter.Engines;

    using PdfSharp.Pdf;
    using PdfSharp.Pdf.IO;

    using Xunit;

    public sealed class PdfMergeTests : IDisposable
    {
        private readonly TestFolder folder = new TestFolder();

        public void Dispose() => this.folder.Dispose();

        /// <summary>
        /// The width of a page identifies its file, and the blank pages have no content.
        /// </summary>
        [Theory]
        [InlineData(PdfMergeMode.NoBlankPage, "100 100 100 100 100 | 200 200 | 300")]
        [InlineData(PdfMergeMode.MultipleOf2, "100 100 100 100 100 -100 | 200 200 | 300")]
        [InlineData(PdfMergeMode.MultipleOf4, "100 100 100 100 100 -100 -100 -100 | 200 200 -200 -200 | 300")]
        [InlineData(PdfMergeMode.MultipleOf8, "100 100 100 100 100 -100 -100 -100 | 200 200 -200 -200 -200 -200 -200 -200 | 300")]
        public void StartsEachFileOnANewSheet(PdfMergeMode mode, string expected)
        {
            ConversionJob job = this.Merge(mode, this.CreatePdf("a.pdf", 100, 5), this.CreatePdf("b.pdf", 200, 2), this.CreatePdf("c.pdf", 300, 1));

            Assert.True(job.State == ConversionState.Done, job.ErrorMessage);
            Assert.Equal(this.folder["a (merged).pdf"], job.OutputFilePath);
            Assert.Equal(expected.Replace(" |", string.Empty), this.DescribePages(job.OutputFilePath));
        }

        [Fact]
        public void SortsTheFilesByName()
        {
            string[] paths = { this.CreatePdf("Lecture 10.pdf", 300, 1), this.CreatePdf("lecture 2.pdf", 200, 1), this.CreatePdf("Lecture 1.pdf", 100, 1) };
            ConversionJob job = this.Merge(PdfMergeMode.NoBlankPage, paths);

            Assert.True(job.State == ConversionState.Done, job.ErrorMessage);
            Assert.Equal("100 200 300", this.DescribePages(job.OutputFilePath));
            Assert.Equal("Lecture 1.pdf, lecture 2.pdf, Lecture 10.pdf", job.InputDescription);
        }

        [Fact]
        public void BlankPagesLookLikeTheLastPage()
        {
            using (PdfDocument document = new PdfDocument())
            {
                AddPage(document, 100);
                AddPage(document, 200);
                PdfPage last = AddPage(document, 400);
                last.CropBox = new PdfRectangle(new PdfSharp.Drawing.XRect(10, 10, 300, 40));
                last.Rotate = 90;
                document.Save(this.folder["a.pdf"]);
            }

            ConversionJob job = this.Merge(PdfMergeMode.MultipleOf4, this.folder["a.pdf"], this.CreatePdf("b.pdf", 200, 1));

            Assert.True(job.State == ConversionState.Done, job.ErrorMessage);
            using (PdfDocument output = PdfReader.Open(job.OutputFilePath, PdfDocumentOpenMode.Import))
            {
                foreach (PdfPage page in new[] { output.Pages[2], output.Pages[3] })
                {
                    Assert.Equal((90, 400, 300), (page.Rotate, page.MediaBox.Width, page.CropBox.Width));
                }
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void NamesTheFileThatCannotBeRead(bool isProtected)
        {
            string path = this.folder["b.pdf"];
            if (isProtected)
            {
                using (PdfDocument document = new PdfDocument())
                {
                    AddPage(document, 100);
                    document.SecuritySettings.UserPassword = "secret";
                    document.Save(path);
                }
            }
            else
            {
                this.folder.Create("b.pdf");
            }

            ConversionJob job = this.Merge(PdfMergeMode.NoBlankPage, InputPostConversionAction.Delete, this.CreatePdf("a.pdf", 100, 1), path, this.CreatePdf("c.pdf", 100, 1));

            string message = isProtected ? Properties.Resources.ErrorPdfProtected : Properties.Resources.ErrorPdfUnreadable;
            Assert.Equal((ConversionState.Failed, string.Format(message, "b.pdf")), (job.State, job.ErrorMessage));
            Assert.Equal(new[] { "a.pdf", "b.pdf", "c.pdf" }, this.GetFileNames());
        }

        [Fact]
        public void RefusesTheOtherFormats()
        {
            ConversionJob job = this.Merge(PdfMergeMode.NoBlankPage, this.CreatePdf("a.pdf", 100, 1), this.folder.Create("b.png"));
            Assert.Equal((ConversionState.Failed, string.Format(Properties.Resources.ErrorMergeOnlyPdf, "b.png")), (job.State, job.ErrorMessage));
        }

        [Fact]
        public void RefusesASingleFile()
        {
            ConversionJob job = this.Merge(PdfMergeMode.MultipleOf2, this.CreatePdf("a.pdf", 100, 1));
            Assert.Equal((ConversionState.Failed, Properties.Resources.ErrorMergeNeedsSeveralFiles), (job.State, job.ErrorMessage));
        }

        [Theory]
        [InlineData(InputPostConversionAction.None, "a (merged).pdf|a.pdf|b.pdf", "")]
        [InlineData(InputPostConversionAction.Delete, "a (merged).pdf|a.pdf|b.pdf", "")]
        [InlineData(InputPostConversionAction.MoveInArchiveFolder, "a (merged).pdf", "a.pdf|b.pdf")]
        public void AppliesThePostConversionActionToEveryFile(InputPostConversionAction action, string files, string archivedFiles)
        {
            ConversionJob job = this.Merge(PdfMergeMode.NoBlankPage, action, this.CreatePdf("a.pdf", 100, 1), this.CreatePdf("b.pdf", 100, 1));

            Assert.True(job.State == ConversionState.Done, job.ErrorMessage);
            Assert.Equal(files, string.Join('|', this.GetFileNames()));
            string archive = Path.Combine(this.folder.Path, job.ConversionPreset.ConversionArchiveFolderName);
            Assert.Equal(archivedFiles, Directory.Exists(archive) ? string.Join('|', Directory.GetFiles(archive).Select(Path.GetFileName).Order()) : string.Empty);
        }

        [Theory]
        [InlineData("/OFF [5 0 R]", "ON", true)]
        [InlineData("/AS [<< /Event /Print /Category [/Print] /OCGs [5 0 R] >>]", "OFF", true)]
        [InlineData("/AS [<< /Event /Print /Category [/Print] /OCGs [5 0 R] >>]", "ON", false)]
        public void RefusesHiddenLayers(string configuration, string printState, bool isRefused)
        {
            this.CreateRawPdf("a.pdf", $"/OCProperties << /OCGs [5 0 R] /D << {configuration} >> >>", string.Empty, $"<< /Type /OCG /Name (Answers) /Usage << /Print << /PrintState /{printState} >> >> >>");
            ConversionJob job = this.Merge(PdfMergeMode.NoBlankPage, this.folder["a.pdf"], this.CreatePdf("b.pdf", 100, 1));
            Assert.Equal(isRefused ? string.Format(Properties.Resources.ErrorPdfHiddenLayers, "a.pdf") : string.Empty, job.ErrorMessage);
        }

        [Fact]
        public void KeepsTheScaleTheRotationAndTheColors()
        {
            this.CreateRawPdf("a.pdf", string.Empty, "/UserUnit 3 /Rotate 5 0 R /Group << /S /Transparency /CS [/ICCBased 6 0 R] >>", "90", "<< /N 4 /Length 7 >> stream\nprofile\nendstream");
            ConversionJob job = this.Merge(PdfMergeMode.MultipleOf2, this.folder["a.pdf"], this.CreatePdf("b.pdf", 100, 1));

            Assert.True(job.State == ConversionState.Done, job.ErrorMessage);
            using (PdfDocument output = PdfReader.Open(job.OutputFilePath, PdfDocumentOpenMode.Import))
            {
                Assert.All(output.Pages.Cast<PdfPage>().Take(2), page => Assert.Equal((90, 3), (page.Rotate, page.Elements.GetReal("/UserUnit"))));
                PdfDictionary profile = output.Pages[0].Elements.GetDictionary("/Group").Elements.GetArray("/CS").Elements.GetDictionary(1);
                Assert.Equal("profile"u8.ToArray(), profile.Stream.Value);
            }
        }

        [Fact]
        public void AFileUsedByAnotherApplicationIsNotDamaged()
        {
            string path = this.CreatePdf("b.pdf", 100, 1);
            using (new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite))
            {
                ConversionJob job = this.Merge(PdfMergeMode.NoBlankPage, this.CreatePdf("a.pdf", 100, 1), path);
                Assert.Equal(ConversionState.Failed, job.State);
                Assert.Contains(path, job.ErrorMessage);
            }
        }

        [Fact]
        public void APresetThatMergesOnlyAcceptsPdf()
        {
            ConversionPreset preset = new ConversionPreset("Test", OutputType.Pdf, "png", "docx");
            preset.Settings = new ConversionSettings { { "PdfMerge", nameof(PdfMergeMode.MultipleOf2) } };
            Assert.Equal(new[] { "png", "docx" }, preset.InputTypes);

            // Done by the save.
            preset.Clean();
            Assert.Equal(new[] { "pdf" }, preset.InputTypes);
        }

        [Fact]
        public void TheDefaultPresetsUseEveryMode()
        {
            string root = AppContext.BaseDirectory.Substring(0, AppContext.BaseDirectory.IndexOf(@"\Tests\", StringComparison.OrdinalIgnoreCase));
            XmlHelpers.LoadFromFile<Settings>("Settings", Path.Combine(root, @"Application\FileConverter\Settings.default.xml"), out Settings settings);

            PdfMergeMode[] modes = settings.ConversionPresets.Where(preset => preset.MergesInputFiles).Select(preset => preset.GetSettingsValue<PdfMergeMode>("PdfMerge")).Order().ToArray();
            Assert.Equal(Enum.GetValues<PdfMergeMode>().Skip(1), modes);
            Assert.False(settings.GetPresetFromName("To Pdf").MergesInputFiles);
        }

        private static PdfPage AddPage(PdfDocument document, int width)
        {
            PdfPage page = document.AddPage();
            page.MediaBox = new PdfRectangle(new PdfSharp.Drawing.XRect(0, 0, width, 50));
            page.Contents.AppendContent().CreateStream("0 0 10 10 re f"u8.ToArray());
            return page;
        }

        private string CreatePdf(string name, int width, int pageCount)
        {
            using (PdfDocument document = new PdfDocument())
            {
                for (int index = 0; index < pageCount; index++)
                {
                    AddPage(document, width);
                }

                document.Save(this.folder[name]);
            }

            return this.folder[name];
        }

        /// <summary>
        /// Create a document with one page and entries that PDFsharp can't write.
        /// </summary>
        private void CreateRawPdf(string name, string catalogEntries, string pageEntries, params string[] otherObjects)
        {
            string[] objects = new[]
            {
                $"<< /Type /Catalog /Pages 2 0 R {catalogEntries} >>",
                "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
                $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 100 50] {pageEntries} >>",
                "null",
            }.Concat(otherObjects).ToArray();

            string content = "%PDF-1.6\n";
            string table = $"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n";
            for (int index = 0; index < objects.Length; index++)
            {
                table += $"{content.Length:d10} 00000 n \n";
                content += $"{index + 1} 0 obj {objects[index]} endobj\n";
            }

            this.folder.Create(name, $"{content}{table}trailer << /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{content.Length}\n%%EOF\n");
        }

        /// <summary>
        /// The width of each page, negative when it is blank.
        /// </summary>
        private string DescribePages(string path)
        {
            using (PdfDocument document = PdfReader.Open(path, PdfDocumentOpenMode.Import))
            {
                return string.Join(' ', document.Pages.Cast<PdfPage>().Select(page => page.MediaBox.Width * (page.Contents.Elements.Count == 0 ? -1 : 1)));
            }
        }

        private string[] GetFileNames() => Directory.GetFiles(this.folder.Path).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToArray();

        private ConversionJob Merge(PdfMergeMode mode, params string[] paths) => this.Merge(mode, InputPostConversionAction.None, paths);

        private ConversionJob Merge(PdfMergeMode mode, InputPostConversionAction action, params string[] paths)
        {
            ConversionPreset preset = new ConversionPreset("Test", OutputType.Pdf, "pdf") { InputPostConversionAction = action, OutputFileNameTemplate = "(p)(f) (merged)" };
            preset.SetSettingsValue("PdfMerge", mode.ToString());
            ConversionJob job = Assert.Single(ConversionJobFactory.Create(preset, paths, new ConverterFactory(new EngineOptions())));
            job.Prepare();
            if (job.State == ConversionState.Ready)
            {
                job.Convert();
            }

            return job;
        }
    }
}
