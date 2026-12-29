namespace FileConverter.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Security.AccessControl;
    using System.Security.Principal;
    using System.Text.RegularExpressions;
    using System.Threading;

    using FileConverter.ConversionJobs;
    using FileConverter.Engines;

    using ImageMagick;

    using Xunit;

    /// <summary>
    /// Convert small files with the real programs.
    /// </summary>
    public sealed class EngineTests : IDisposable
    {
        private readonly TestFolder folder = new TestFolder();

        public void Dispose() => this.folder.Dispose();

        [Theory]
        [InlineData(OutputType.Avif)]
        [InlineData(OutputType.Gif)]
        [InlineData(OutputType.Ico)]
        [InlineData(OutputType.Jpg)]
        [InlineData(OutputType.Pdf)]
        [InlineData(OutputType.Png)]
        [InlineData(OutputType.Webp)]
        public void ConvertsAnImage(OutputType outputType)
        {
            ConversionJob job = this.Convert(new ConversionPreset("Test", outputType, "bmp"), this.CreateImage("image.bmp", 300, 200));
            Assert.True(job.State == ConversionState.Done, job.ErrorMessage);
            Assert.True(new FileInfo(job.OutputFilePath).Length > 0);
        }

        [Fact]
        public void ConvertsAnImageWithALongPath()
        {
            // The output should have the permissions of its folder, not the ones of the temporary folder.
            DirectoryInfo folder = new DirectoryInfo(this.folder.Path);
            DirectorySecurity security = folder.GetAccessControl();
            SecurityIdentifier everyone = new SecurityIdentifier(WellKnownSidType.WorldSid, null);
            security.AddAccessRule(new FileSystemAccessRule(everyone, FileSystemRights.Read, InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            folder.SetAccessControl(security);

            string path = this.folder[new string('a', 258 - this.folder.Path.Length - 5) + ".bmp"];
            this.CreateImage(Path.GetFileName(path), 30, 20);
            ConversionJob job = this.Convert(new ConversionPreset("Test", OutputType.Png, "bmp"), path);
            Assert.True(job.State == ConversionState.Done, job.ErrorMessage);
            AuthorizationRuleCollection rules = new FileInfo(job.OutputFilePath).GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier));
            Assert.Contains(rules.Cast<FileSystemAccessRule>(), rule => rule.IdentityReference.Equals(everyone));
            Assert.Equal(new[] { path, Path.ChangeExtension(path, "png") }, Directory.GetFileSystemEntries(this.folder.Path).Order());
        }

        [Fact]
        public void TransformsAnImage()
        {
            ConversionPreset preset = new ConversionPreset("Test", OutputType.Png, "jpg");
            preset.SetSettingsValue("ImageScale", "0.5");
            preset.SetSettingsValue("ImageRotation", "90");
            ConversionJob job = this.Convert(preset, this.CreateImage("image.jpg", 300, 200));

            MagickImageInfo info = new MagickImageInfo(job.OutputFilePath);
            Assert.Equal((100u, 150u), (info.Width, info.Height));
        }

        [Fact]
        public void CreatesAnIconWithASupportedSize()
        {
            ConversionJob job = this.Convert(new ConversionPreset("Test", OutputType.Ico, "png"), this.CreateImage("image.png", 700, 600));
            MagickImageInfo info = new MagickImageInfo(job.OutputFilePath);
            Assert.Equal(256u, Math.Max(info.Width, info.Height));
        }

        [Fact]
        public void ConvertsEveryPageOfADocument()
        {
            using (MagickImageCollection pages = new MagickImageCollection())
            {
                for (int index = 1; index <= 5; index++)
                {
                    pages.Add(new MagickImage(MagickColors.White, (uint)(100 * index), 100));
                }

                pages.Write(this.folder["document.pdf"]);
            }

            ConversionJob job = this.Convert(new ConversionPreset("Test", OutputType.Png, "pdf"), this.folder["document.pdf"]);

            Assert.True(job.State == ConversionState.Done, job.ErrorMessage);
            uint[] widths = Directory.GetFiles(this.folder.Path, "*.png").OrderBy(path => path.Length).ThenBy(path => path).Select(path => new MagickImageInfo(path).Width).ToArray();
            Assert.Equal(5, widths.Length);
            Assert.Equal(widths.Order(), widths);
            Assert.Equal(5, widths.Distinct().Count());
        }

        [Fact]
        public void ExplainsTheFailureOfADamagedFile()
        {
            ConversionJob image = this.Convert(new ConversionPreset("Test", OutputType.Png, "jpg"), this.folder.Create("image.jpg"));
            ConversionJob sound = this.Convert(new ConversionPreset("Test", OutputType.Mp3, "wav"), this.folder.Create("sound.wav"));

            Assert.All(new[] { image, sound }, job => Assert.Equal(ConversionState.Failed, job.State));
            Assert.All(new[] { image, sound }, job => Assert.NotEmpty(job.ErrorMessage));
            Assert.Equal(2, Directory.GetFiles(this.folder.Path).Length);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("\"-loglevel\" -level+error")]
        public void KeepsTheOriginalOfATruncatedSound(string customCommand)
        {
            // A header that announces one second of silence, but only half of it.
            using (BinaryWriter writer = new BinaryWriter(File.Create(this.folder["sound.wav"])))
            {
                writer.Write("RIFF"u8);
                writer.Write(36 + 88200);
                writer.Write("WAVEfmt "u8);
                writer.Write(16);
                writer.Write((short)1);
                writer.Write((short)1);
                writer.Write(44100);
                writer.Write(88200);
                writer.Write((short)2);
                writer.Write((short)16);
                writer.Write("data"u8);
                writer.Write(88200);
                writer.Write(new byte[44101]);
            }

            ConversionPreset preset = new ConversionPreset("Test", OutputType.Mp3, "wav") { InputPostConversionAction = InputPostConversionAction.Delete };
            if (customCommand != null)
            {
                preset.SetSettingsValue("EnableFFMPEGCustomCommand", "True");
                preset.SetSettingsValue("FFMPEGCustomCommand", customCommand);
            }

            ConversionJob job = this.Convert(preset, this.folder["sound.wav"]);

            Assert.True(job.State == ConversionState.Done, job.ErrorMessage);
            Assert.True(File.Exists(this.folder["sound.wav"]));
        }

        [Fact]
        public void StopsAStuckGhostscript()
        {
            EngineOptions options = new EngineOptions { GhostscriptPath = TestFolder.StuckProgramPath, GhostscriptTimeout = TimeSpan.FromSeconds(1) };
            Assert.Throws<TimeoutException>(() => new PdfPageCounter(options).Count(this.folder.Create("stuck.pdf")));
            Assert.True(SpinWait.SpinUntil(() => !Process.GetProcessesByName("StuckProgram").Any(), TimeSpan.FromSeconds(10)));
        }

        [Theory]
        [InlineData(200, 100, 1000000, 4, 4)]
        [InlineData(200, 5, 1000000, 1, 4)]
        [InlineData(600, 100, 1000000, 1, 4)]
        [InlineData(200, 1, 1000000, 1, 1)]
        [InlineData(200, 1000, 300000000, 24, 2)]
        public void SharesThePagesBetweenTheThreads(float dpi, int pages, long fileSize, int size, int workers)
        {
            Assert.Equal(new PdfBatches(size, workers), PdfBatches.Create(dpi, pages, fileSize, 4));
        }

        [Fact]
        public void EveryInputIsKnown()
        {
            Assert.Equal(62, Formats.InputExtensions.Count());
            Assert.All(Formats.InputExtensions, extension => Assert.NotEqual(FormatCategories.Misc, Formats.GetCategory(extension)));
            Assert.All(Formats.InputExtensions, extension => Assert.Contains(Enum.GetValues<OutputType>(), type => Formats.IsCompatible(type, Formats.GetCategory(extension))));
            Assert.Equal("jpg", Formats.GetExtension(@"C:\folder.x\Image.JPG"));
        }

        [Fact]
        public void TranslationsAreFound()
        {
            string english = Properties.Resources.ResourceManager.GetString("ConversionStateFailed", CultureInfo.InvariantCulture);
            string french = Properties.Resources.ResourceManager.GetString("ConversionStateFailed", new CultureInfo("fr-FR"));
            Assert.NotEqual(english, french);
            Assert.Subset(Languages.GetSupportedCultures().Select(culture => culture.Name).ToHashSet(), new HashSet<string> { "en", "fr-FR", "zh-CN", "zh-TW" });
            Assert.NotEqual(english, Properties.Resources.ResourceManager.GetString("ConversionStateFailed", new CultureInfo("ur")));
        }

        /// <summary>
        /// The types used by the settings window are written as text, so the compiler doesn't check them.
        /// </summary>
        [Fact]
        public void TypesOfTheSettingsWindowExist()
        {
            string root = AppContext.BaseDirectory.Substring(0, AppContext.BaseDirectory.IndexOf(@"\Tests\", StringComparison.OrdinalIgnoreCase));
            string xaml = File.ReadAllText(Path.Combine(root, @"Application\FileConverter\Views\Resources\ConversionPresetTemplates.xaml"));
            string[] types = Regex.Matches(xaml, @"\|(FileConverter\.[\w.]+)").Select(match => match.Groups[1].Value).Distinct().ToArray();
            Assert.NotEmpty(types);
            Assert.All(types, type => Assert.NotNull(typeof(ConversionPreset).Assembly.GetType(type)));
        }

        private string CreateImage(string name, uint width, uint height)
        {
            using (MagickImage image = new MagickImage(MagickColors.Orange, width, height))
            {
                image.Write(this.folder[name]);
            }

            return this.folder[name];
        }

        private ConversionJob Convert(ConversionPreset preset, string path)
        {
            ConversionJob job = new ConversionJob(preset, path, new ConverterFactory(new EngineOptions()).Create(preset, path));
            job.Prepare();
            if (job.State == ConversionState.Ready)
            {
                job.Convert();
            }

            return job;
        }
    }
}
