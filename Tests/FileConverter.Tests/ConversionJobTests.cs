namespace FileConverter.Tests
{
    using System;
    using System.IO;
    using System.Linq;

    using FileConverter.ConversionJobs;

    using Xunit;

    /// <summary>
    /// What happens to the files of the user: nothing should be lost.
    /// </summary>
    public sealed class ConversionJobTests : IDisposable
    {
        private readonly TestFolder folder = new TestFolder();

        public void Dispose() => this.folder.Dispose();

        [Theory]
        [InlineData(InputPostConversionAction.None, true, false)]
        [InlineData(InputPostConversionAction.MoveInArchiveFolder, false, true)]
        [InlineData(InputPostConversionAction.Delete, false, false)]
        public void AppliesThePostConversionAction(InputPostConversionAction action, bool isKept, bool isArchived)
        {
            ConversionPreset preset = CreatePreset(OutputType.Png, action);
            ConversionJob job = this.Run(preset, "a.jpg", new TestConverter());

            Assert.Equal(ConversionState.Done, job.State);
            Assert.Equal("output", File.ReadAllText(this.folder["a.png"]));
            Assert.Equal(isKept, File.Exists(this.folder["a.jpg"]));
            Assert.Equal(isArchived, File.Exists(Path.Combine(this.folder.Path, preset.ConversionArchiveFolderName, "a.jpg")));
        }

        [Fact]
        public void KeepsTheInputWhenTheConversionFails()
        {
            TestConverter converter = new TestConverter
            {
                OnConvert = context =>
                {
                    TestConverter.CreateOutputs(context);
                    throw new ConversionException("The reason.");
                }
            };
            ConversionJob job = this.Run(CreatePreset(OutputType.Png, InputPostConversionAction.Delete), "a.jpg", converter);

            Assert.Equal((ConversionState.Failed, "The reason."), (job.State, job.ErrorMessage));
            Assert.Equal("input", File.ReadAllText(this.folder["a.jpg"]));
            Assert.False(File.Exists(this.folder["a.png"]));
            Assert.True(converter.IsDisposed);
        }

        [Fact]
        public void KeepsTheInputWhenItIsDamaged()
        {
            ConversionJob job = this.Run(CreatePreset(OutputType.Png, InputPostConversionAction.Delete), "a.jpg", new TestConverter
            {
                OnConvert = context =>
                {
                    context.Progress.KeepInputFile("Damaged.");
                    TestConverter.CreateOutputs(context);
                }
            });

            Assert.Equal(ConversionState.Done, job.State);
            Assert.True(File.Exists(this.folder["a.jpg"]));
        }

        [Fact]
        public void KeepsTheInputWhenAnOutputIsMissing()
        {
            ConversionJob job = this.Run(CreatePreset(OutputType.Png, InputPostConversionAction.Delete), "a.jpg", new TestConverter
            {
                OnCount = () => 2,
                OnConvert = context => File.WriteAllText(context.OutputPaths[0], "output")
            });

            Assert.Equal(ConversionState.Done, job.State);
            Assert.True(File.Exists(this.folder["a.jpg"]));
        }

        [Fact]
        public void RemembersTheFirstOutputAfterTheConversionOfSeveralPages()
        {
            ConversionJob job = this.Run(CreatePreset(OutputType.Png), "a.jpg", new TestConverter
            {
                OnCount = () => 3,
                OnConvert = context =>
                {
                    TestConverter.CreateOutputs(context);
                    context.Progress.SetOutputIndex(3);
                }
            });

            Assert.Equal(ConversionState.Done, job.State);
            Assert.NotEqual(job.OutputFilePath, job.FirstOutputFilePath);
            Assert.Equal(this.folder["a.png"], job.FirstOutputFilePath);
            Assert.True(File.Exists(job.FirstOutputFilePath));
        }

        [Fact]
        public void NeverOverwritesAnExistingFile()
        {
            this.folder.Create("a.png", "other");
            ConversionJob job = this.Run(CreatePreset(OutputType.Png), "a.jpg", new TestConverter());

            Assert.Equal(ConversionState.Done, job.State);
            Assert.Equal("other", File.ReadAllText(this.folder["a.png"]));
            Assert.Equal("output", File.ReadAllText(job.OutputFilePath));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void NeverDeletesAFileCreatedByAnotherApplication(bool isCreatedDuringTheConversion)
        {
            void CreateOtherFile() => File.WriteAllText(this.folder["a.png"], "other");
            TestConverter converter = new TestConverter
            {
                OnConvert = context =>
                {
                    CreateOtherFile();
                    TestConverter.CreateOutputs(context);
                }
            };
            ConversionJob job = new ConversionJob(CreatePreset(OutputType.Png, InputPostConversionAction.Delete), this.folder.Create("a.jpg"), converter);
            job.Prepare();
            if (!isCreatedDuringTheConversion)
            {
                CreateOtherFile();
            }

            job.Convert();

            Assert.Equal(ConversionState.Done, job.State);
            Assert.Equal("other", File.ReadAllText(this.folder["a.png"]));
            Assert.Equal("output", File.ReadAllText(this.folder["a (2).png"]));
            Assert.Equal(2, Directory.GetFileSystemEntries(this.folder.Path).Length);
        }

        [Fact]
        public void GivesBackItsNameToTheInputAfterAFailure()
        {
            // The output has the name of the input, that will be deleted.
            ConversionJob job = this.Run(CreatePreset(OutputType.Png, InputPostConversionAction.Delete), "a.png", new TestConverter
            {
                OnConvert = _ => throw new InvalidDataException()
            });

            Assert.Equal(ConversionState.Failed, job.State);
            Assert.Equal("input", File.ReadAllText(this.folder["a.png"]));
            Assert.Single(Directory.GetFiles(this.folder.Path));
        }

        [Fact]
        public void ReplacesTheInputByTheOutput()
        {
            this.Run(CreatePreset(OutputType.Png, InputPostConversionAction.Delete), "a.png", new TestConverter());

            Assert.Equal("output", File.ReadAllText(this.folder["a.png"]));
            Assert.Single(Directory.GetFiles(this.folder.Path));
        }

        [Fact]
        public void CancelDeletesTheOutput()
        {
            ConversionJob job = null;
            bool isCancellationRequested = false;
            TestConverter converter = new TestConverter
            {
                OnConvert = context =>
                {
                    TestConverter.CreateOutputs(context);
                    job.CancelCommand.Execute(null);
                    isCancellationRequested = context.CancellationToken.IsCancellationRequested;
                }
            };
            job = new ConversionJob(CreatePreset(OutputType.Png, InputPostConversionAction.Delete), this.folder.Create("a.jpg"), converter);
            job.Prepare();
            job.Convert();

            Assert.True(isCancellationRequested);
            Assert.Equal((ConversionState.Failed, Properties.Resources.ErrorCanceled), (job.State, job.ErrorMessage));
            Assert.Equal(new[] { this.folder["a.jpg"] }, Directory.GetFileSystemEntries(this.folder.Path));
        }

        [Fact]
        public void RefusesAnIncompatibleInput()
        {
            ConversionJob job = this.Run(CreatePreset(OutputType.Mp3), "a.jpg", new TestConverter());
            Assert.Equal((ConversionState.Failed, Properties.Resources.ErrorInputTypeIncompatibleWithOutputType), (job.State, job.ErrorMessage));
        }

        private static ConversionPreset CreatePreset(OutputType outputType, InputPostConversionAction action = InputPostConversionAction.None)
        {
            return new ConversionPreset("Test", outputType, "jpg") { InputPostConversionAction = action };
        }

        private ConversionJob Run(ConversionPreset preset, string name, IConverter converter)
        {
            ConversionJob job = new ConversionJob(preset, this.folder.Create(name), converter);
            job.Prepare();
            if (job.State == ConversionState.Ready)
            {
                job.Convert();
            }

            return job;
        }
    }
}
