namespace FileConverter.Tests
{
    using System;
    using System.IO;
    using System.Threading;

    using FileConverter.ConversionJobs;
    using FileConverter.Services;

    using Xunit;

    /// <summary>
    /// Run the conversion queue with simulated conversions, as if the computer had more processors than the one of the tests.
    /// </summary>
    public sealed class QueueTests : IDisposable
    {
        private static readonly ConversionPreset Preset = new ConversionPreset("Test", OutputType.Png, "jpg");

        private readonly TestFolder folder = new TestFolder();
        private readonly Counter counter = new Counter();

        public void Dispose() => this.folder.Dispose();

        [Theory]
        [InlineData(0, 32, 6, 2, 16)]
        [InlineData(0, 4, 2, 2, 2)]
        [InlineData(8, 32, 8, 4, 8)]
        public void LimitsSimultaneousConversions(int setting, int processors, int images, int heavies, int total)
        {
            ConversionService service = new ConversionService(setting, processors);

            // Enough to start all the simultaneous conversions on a slow machine.
            TimeSpan duration = TimeSpan.FromMilliseconds(500 + (total * 50));

            // The limited conversions are first: they should not prevent the other ones from starting.
            foreach (ConversionJobCategory category in new[] { ConversionJobCategory.Heavy, ConversionJobCategory.Image, ConversionJobCategory.Default })
            {
                int count = category == ConversionJobCategory.Heavy ? 4 : Math.Min(18, (total * 2) + 2);
                for (int index = 0; index < count; index++)
                {
                    service.RegisterConversionJob(this.CreateJob($"{category}-{index}.jpg", new TestConverter
                    {
                        Category = category,
                        OnConvert = context =>
                        {
                            this.counter.Add(category, 1);
                            Thread.Sleep(duration);
                            TestConverter.CreateOutputs(context);
                            this.counter.Add(category, -1);
                        }
                    }));
                }
            }

            bool succeeded = false;
            service.ConversionJobsTerminated += (sender, args) => succeeded = args.AllConversionsSucceed;
            service.ConvertFilesAsync();
            service.WaitForConversions();

            Assert.True(succeeded);
            Assert.Equal((images, heavies, total), (this.counter.Maximum(ConversionJobCategory.Image), this.counter.Maximum(ConversionJobCategory.Heavy), this.counter.Maximum(null)));
        }

        [Fact]
        public void OpensDocumentsOnlyWhenTheirConversionStarts()
        {
            ConversionService service = new ConversionService(0, 32);
            for (int index = 0; index < 6; index++)
            {
                service.RegisterConversionJob(this.CreateJob($"{index}.jpg", new TestConverter
                {
                    Category = ConversionJobCategory.Heavy,
                    IsPreparationSlow = true,
                    OnCount = () =>
                    {
                        this.counter.Add(ConversionJobCategory.Heavy, 1);
                        Thread.Sleep(200);
                        return 1;
                    },
                    OnConvert = context =>
                    {
                        TestConverter.CreateOutputs(context);
                        this.counter.Add(ConversionJobCategory.Heavy, -1);
                    }
                }));
            }

            service.ConvertFilesAsync();
            service.WaitForConversions();

            Assert.All(service.ConversionJobs, job => Assert.Equal(ConversionState.Done, job.State));
            Assert.Equal(2, this.counter.Maximum(null));
        }

        [Fact]
        public void OneFailureDoesNotStopTheOtherConversions()
        {
            ConversionService service = new ConversionService(1, 4);
            service.RegisterConversionJob(this.CreateJob("0.jpg", new TestConverter { OnCount = () => throw new InvalidDataException() }));
            service.RegisterConversionJob(this.CreateJob("1.jpg", new TestConverter { OnConvert = _ => throw new InvalidDataException() }));
            service.RegisterConversionJob(this.CreateJob("2.jpg", new TestConverter()));

            bool? succeeded = null;
            service.ConversionJobsTerminated += (sender, args) => succeeded = args.AllConversionsSucceed;
            service.ConvertFilesAsync();
            service.WaitForConversions();

            Assert.False(succeeded);
            Assert.Equal(ConversionState.Failed, service.ConversionJobs[0].State);
            Assert.Equal(ConversionState.Failed, service.ConversionJobs[1].State);
            Assert.Equal(ConversionState.Done, service.ConversionJobs[2].State);
        }

        private ConversionJob CreateJob(string name, IConverter converter) => new ConversionJob(Preset, this.folder.Create(name), converter);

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
    }
}