namespace FileConverter.Tests
{
    using System;
    using System.Diagnostics;
    using System.IO;
    using System.Linq;
    using System.Threading;

    using CommunityToolkit.Mvvm.DependencyInjection;

    using FileConverter.ConversionJobs;
    using FileConverter.Services;

    using Xunit;

    /// <summary>
    /// Run the conversion queue with simulated conversions, as if the computer had more processors than the one of the tests.
    /// </summary>
    public class QueueTests
    {
        private static readonly TestSettings Settings = new TestSettings();

        private readonly string folder = Directory.CreateTempSubdirectory("FileConverter-tests-").FullName;

        static QueueTests()
        {
            Environment.SetEnvironmentVariable("FILECONVERTER_DATA_FOLDER", Directory.CreateTempSubdirectory("FileConverter-data-").FullName);
            Ioc.Default.ConfigureServices(new TestServices());
        }

        [Theory]
        [InlineData(0, 32, 6, 2, 16)]
        [InlineData(0, 4, 2, 2, 2)]
        [InlineData(8, 32, 8, 4, 8)]
        public void LimitsSimultaneousConversions(int setting, int processors, int images, int heavies, int total)
        {
            Settings.Settings.MaximumNumberOfSimultaneousConversions = setting;
            ConversionService service = new ConversionService(Settings, processors);
            Counter counter = new Counter();

            // Enough to start all the simultaneous conversions on a slow machine.
            TimeSpan duration = TimeSpan.FromMilliseconds(500 + (total * 50));

            // The limited conversions are first: they should not prevent the other ones from starting.
            foreach (ConversionJobCategory category in new[] { ConversionJobCategory.Heavy, ConversionJobCategory.Image, ConversionJobCategory.Default })
            {
                int count = category == ConversionJobCategory.Heavy ? 4 : Math.Min(18, (total * 2) + 2);
                for (int index = 0; index < count; index++)
                {
                    service.RegisterConversionJob(new TestJob(this.CreateFile($"{category}-{index}.jpg"), category, counter, duration));
                }
            }

            bool succeeded = false;
            service.ConversionJobsTerminated += (sender, args) => succeeded = args.AllConversionsSucceed;
            service.ConvertFilesAsync();
            service.WaitForConversions();

            Assert.True(succeeded);
            Assert.Equal((images, heavies, total), (counter.Maximum(ConversionJobCategory.Image), counter.Maximum(ConversionJobCategory.Heavy), counter.Maximum(null)));
        }

        [Fact]
        public void OpensDocumentsOnlyWhenTheirConversionStarts()
        {
            Settings.Settings.MaximumNumberOfSimultaneousConversions = 0;
            ConversionService service = new ConversionService(Settings, 32);
            Counter counter = new Counter();
            for (int index = 0; index < 6; index++)
            {
                service.RegisterConversionJob(new DocumentJob(this.CreateFile($"{index}.jpg"), counter));
            }

            service.ConvertFilesAsync();
            service.WaitForConversions();

            Assert.All(service.ConversionJobs, job => Assert.Equal(ConversionState.Done, job.State));
            Assert.Equal(2, counter.Maximum(null));
        }

        [Fact]
        public void CancelStopsStuckProgram()
        {
            ConversionService service = new ConversionService(Settings, 4);
            StuckFfmpegJob job = new StuckFfmpegJob(this.CreateFile("stuck.wav"));
            service.RegisterConversionJob(job);
            service.ConvertFilesAsync();
            Assert.True(SpinWait.SpinUntil(() => job.State == ConversionState.InProgress, TimeSpan.FromSeconds(30)));
            Thread.Sleep(500);

            job.CancelCommand.Execute(null);

            Stopwatch watch = Stopwatch.StartNew();
            service.WaitForConversions();
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20));
            Assert.Equal(ConversionState.Failed, job.State);
        }

        [Fact]
        public void StuckGhostscriptIsStoppedAndFails()
        {
            string path = ConversionJob_ImageMagick.GhostscriptPath;
            int timeout = ConversionJob_ImageMagick.PdfPageCountTimeout;
            try
            {
                ConversionJob_ImageMagick.GhostscriptPath = StuckProgramPath;
                ConversionJob_ImageMagick.PdfPageCountTimeout = 1000;
                Assert.Throws<TimeoutException>(() => ConversionJob_ImageMagick.GetPdfPageCount(this.CreateFile("stuck.pdf")));
            }
            finally
            {
                ConversionJob_ImageMagick.GhostscriptPath = path;
                ConversionJob_ImageMagick.PdfPageCountTimeout = timeout;
            }

            Assert.True(SpinWait.SpinUntil(() => !Process.GetProcessesByName("StuckProgram").Any(), TimeSpan.FromSeconds(10)));
        }

        [Fact]
        public void TranslationsAreFound()
        {
            string english = Properties.Resources.ResourceManager.GetString("ConversionStateFailed", System.Globalization.CultureInfo.InvariantCulture);
            string french = Properties.Resources.ResourceManager.GetString("ConversionStateFailed", new System.Globalization.CultureInfo("fr-FR"));
            Assert.NotEqual(english, french);
            Assert.Contains(Helpers.GetSupportedCultures(), culture => culture.Name == "fr-FR");
        }

        // Not in the folder of the tests, where the files of its .NET would be mixed with the ones of the application.
        private static string StuckProgramPath
        {
            get
            {
                string configuration = AppContext.BaseDirectory.Contains($"{Path.DirectorySeparatorChar}Release{Path.DirectorySeparatorChar}") ? "Release" : "Debug";
                string root = AppContext.BaseDirectory.Substring(0, AppContext.BaseDirectory.IndexOf(@"\Tests\", StringComparison.OrdinalIgnoreCase));
                return Path.Combine(root, "Tests", "StuckProgram", "bin", "x64", configuration, "net10.0", "StuckProgram.exe");
            }
        }

        private string CreateFile(string name)
        {
            string path = Path.Combine(this.folder, name);
            File.WriteAllText(path, "test");
            return path;
        }

        private class Counter
        {
            private readonly int[] running = new int[4];
            private readonly int[] maximum = new int[4];

            public int Maximum(ConversionJobCategory? category) => this.maximum[category.HasValue ? (int)category : 3];

            public void Add(ConversionJobCategory category, int value)
            {
                lock (this.running)
                {
                    foreach (int index in new[] { (int)category, 3 })
                    {
                        this.running[index] += value;
                        this.maximum[index] = Math.Max(this.maximum[index], this.running[index]);
                    }
                }
            }
        }

        private class TestJob : ConversionJob
        {
            private readonly Counter counter;
            private readonly TimeSpan duration;

            public TestJob(string path, ConversionJobCategory category, Counter counter, TimeSpan duration) : base(new ConversionPreset("Test", OutputType.Png, "jpg"), path)
            {
                this.Category = category;
                this.counter = counter;
                this.duration = duration;
            }

            public override ConversionJobCategory Category { get; }

            protected override void Convert()
            {
                this.counter.Add(this.Category, 1);
                Thread.Sleep(this.duration);
                File.WriteAllText(this.OutputFilePath, "test");
                this.counter.Add(this.Category, -1);
            }
        }

        private class DocumentJob : ConversionJob
        {
            private readonly Counter counter;

            public DocumentJob(string path, Counter counter) : base(new ConversionPreset("Test", OutputType.Png, "jpg"), path) => this.counter = counter;

            public override ConversionJobCategory Category => ConversionJobCategory.Heavy;

            public override bool IsPreparationSlow => true;

            protected override int GetOutputFilesCount()
            {
                this.counter.Add(this.Category, 1);
                Thread.Sleep(200);
                return 1;
            }

            protected override void Convert()
            {
                File.WriteAllText(this.OutputFilePath, "test");
                this.counter.Add(this.Category, -1);
            }
        }

        private class StuckFfmpegJob : ConversionJob_FFMPEG
        {
            public StuckFfmpegJob(string path) : base(new ConversionPreset("Test", OutputType.Mp3, "wav"), path)
            {
            }

            protected override string FfmpegPath => StuckProgramPath;
        }

        private class TestSettings : ISettingsService
        {
            public Settings Settings { get; } = new Settings();

            public bool PostInstallationInitialization() => true;

            public bool SaveSettings() => true;

            public void RevertSettings()
            {
            }
        }

        private class TestServices : IServiceProvider
        {
            public object GetService(Type type) => type == typeof(ISettingsService) ? Settings : null;
        }
    }
}