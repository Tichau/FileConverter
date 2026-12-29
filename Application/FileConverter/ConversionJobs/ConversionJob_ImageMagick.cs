// <copyright file="ConversionJob_ImageMagick.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.ConversionJobs
{
    using System;
    using System.Diagnostics;
    using System.Text.RegularExpressions;
    using System.Threading;
    using System.Threading.Tasks;

    using ImageMagick;

    using Debug = FileConverter.Diagnostics.Debug;

    public class ConversionJob_ImageMagick : ConversionJob
    {
        private const float BaseDpiForPdfConversion = 200f;
        private const float MinimumPdfDpi = 72f;
        private const float MaximumPdfDpi = 600f;
        private const int PdfPageCountTimeout = 60000;
        private const float HighPdfDpi = 300f;
        private const int MaximumPdfBatchSize = 4;
        private const int MaximumPdfBatchSizeForHugeFiles = 24;
        private const long MaximumPdfCopiedSize = 10L * 1024 * 1024 * 1024;

        private static readonly int PdfWorkerCount = Math.Min(4, Environment.ProcessorCount);
        private static readonly SemaphoreSlim PdfWorkers = new SemaphoreSlim(PdfWorkerCount);

        private bool isInputFilePdf;
        private MagickGeometry scaledSize;
        private int pageCount;

        public ConversionJob_ImageMagick() : base()
        {
        }

        public ConversionJob_ImageMagick(ConversionPreset conversionPreset, string inputFilePath) : base(conversionPreset, inputFilePath)
        {
        }

        public override ConversionJobCategory Category => ConversionJobCategory.Image;

        public override bool IsPreparationSlow => System.IO.Path.GetExtension(this.InputFilePath).ToLowerInvariant() == ".pdf";

        public static int GetPdfPageCount(string pdfFilePath)
        {
            try
            {
                return ConversionJob_ImageMagick.QueryPdfPageCount(pdfFilePath);
            }
            catch (Exception exception) when (!(exception is TimeoutException))
            {
                Debug.Log($"Can't get the page count, render the document instead: {exception.Message}");
            }

            ConversionJob_ImageMagick.InitializeGhostscript();

            using (MagickImageCollection images = new MagickImageCollection())
            {
                images.Read(pdfFilePath);

                return images.Count;
            }
        }

        /// <summary>
        /// Ask the page count to Ghostscript, a lot faster than rendering all the pages to count them.
        /// </summary>
        private static int QueryPdfPageCount(string pdfFilePath)
        {
            string applicationDirectory = System.IO.Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location);
            string path = pdfFilePath.Replace('\\', '/');
            ProcessStartInfo startInfo = new ProcessStartInfo(System.IO.Path.Combine(applicationDirectory, "gswin64c.exe"))
            {
                Arguments = $"-q -dNODISPLAY -dBATCH -dNOPAUSE \"--permit-file-read={path}\" \"-sPdfPath={path}\" -c \"PdfPath (r) file runpdfbegin (PageCount:) print pdfpagecount = quit\"",
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true
            };

            using (Process process = Process.Start(startInfo))
            {
                Task<string> outputTask = process.StandardOutput.ReadToEndAsync();
                if (!process.WaitForExit(PdfPageCountTimeout))
                {
                    try
                    {
                        process.Kill();
                    }
                    catch (Exception exception)
                    {
                        Debug.Log($"Can't stop Ghostscript: {exception.Message}");
                    }

                    // Rendering the document would probably be stuck too.
                    throw new TimeoutException($"Ghostscript can't count the pages of '{pdfFilePath}' in {PdfPageCountTimeout / 1000}s.");
                }

                string output = outputTask.Result;

                Match match = Regex.Match(output, @"PageCount:(\d+)");
                if (process.ExitCode != 0 || !match.Success || !int.TryParse(match.Groups[1].Value, out int count) || count <= 0)
                {
                    throw new Exception($"Ghostscript exit code: {process.ExitCode}, output: {output}");
                }

                return count;
            }
        }

        private static void InitializeGhostscript()
        {
            string applicationDirectory = System.IO.Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location);
            MagickNET.SetGhostscriptDirectory(applicationDirectory);
        }

        protected override void Initialize()
        {
            base.Initialize();

            ConversionJob_ImageMagick.InitializeGhostscript();

            this.isInputFilePdf = System.IO.Path.GetExtension(this.InputFilePath).ToLowerInvariant() == ".pdf";

            if (this.ConversionPreset == null)
            {
                throw new Exception("The conversion preset must be valid.");
            }
        }

        protected override int GetOutputFilesCount()
        {
            if (System.IO.Path.GetExtension(this.InputFilePath).ToLowerInvariant() == ".pdf")
            {
                this.pageCount = ConversionJob_ImageMagick.GetPdfPageCount(this.InputFilePath);
                return this.pageCount;
            }

            return 1;
        }

        protected override void Convert()
        {
            if (this.ConversionPreset == null)
            {
                throw new Exception("The conversion preset must be valid.");
            }

            this.CurrentOutputFilePathIndex = 0;

            if (this.isInputFilePdf)
            {
                this.ConvertPdf();
            }
            else
            {
                MagickReadSettings readSettings = new MagickReadSettings();

                string inputExtension = System.IO.Path.GetExtension(this.InputFilePath).ToLowerInvariant();
                switch (inputExtension)
                {
                    case ".avif":
                        // Explicitly set AVIF format for proper reading
                        readSettings.Format = MagickFormat.Avif;
                        break;

                    case ".cr2":
                        // Requires an explicit image format otherwise the image is interpreted as a TIFF image.
                        readSettings.Format = MagickFormat.Cr2;
                        break;

                    case ".dng":
                        // Requires an explicit image format otherwise the image is interpreted as a TIFF image.
                        readSettings.Format = MagickFormat.Dng;
                        break;

                    case ".gif":
                        // Get the first frame of the gif for conversion.
                        // Maybe in the future make this user selectable.
                        readSettings.FrameIndex = 0;
                        break;

                    case ".jpg":
                    case ".jpeg":
                        this.InitializeJpegScale(readSettings);
                        break;

                    default:
                        break;
                }

                using (MagickImage image = new MagickImage(this.InputFilePath, readSettings))
                {
                    Debug.Log($"Load image {this.InputFilePath} succeed.");
                    this.ConvertImage(image, this.OutputFilePath);
                }
            }
        }

        /// <summary>
        /// A jpeg image can be decoded at a reduced size (1/2, 1/4 or 1/8), a lot faster than decoding all the pixels to scale them down.
        /// </summary>
        private void InitializeJpegScale(MagickReadSettings readSettings)
        {
            if (!this.ConversionPreset.IsRelevantSetting(ConversionPreset.ConversionSettingKeys.ImageScale))
            {
                return;
            }

            float scaleFactor = this.ConversionPreset.GetSettingsValue<float>(ConversionPreset.ConversionSettingKeys.ImageScale);
            if (scaleFactor <= 0f || scaleFactor > 0.5f)
            {
                return;
            }

            MagickImageInfo info = new MagickImageInfo(this.InputFilePath);
            uint width = (uint)Math.Max(1, Math.Floor((info.Width * scaleFactor) + 0.5));
            uint height = (uint)Math.Max(1, Math.Floor((info.Height * scaleFactor) + 0.5));
            this.scaledSize = new MagickGeometry(width, height) { IgnoreAspectRatio = true };
            readSettings.SetDefine(MagickFormat.Jpeg, "size", $"{width}x{height}");
        }

        private void ConvertPdf()
        {
            float dpi = this.ConversionPreset.GetSettingsValue<float>(ConversionPreset.ConversionSettingKeys.DocumentDpi);
            dpi = Math.Max(MinimumPdfDpi, Math.Min(MaximumPdfDpi, dpi));

            float scaleFactor = this.ConversionPreset.GetSettingsValue<float>(ConversionPreset.ConversionSettingKeys.ImageScale);
            if (Math.Abs(scaleFactor - 1f) >= 0.005f)
            {
                Debug.Log($"Apply scale factor: {scaleFactor * 100}%.");

                dpi *= scaleFactor;
            }

            Debug.Log($"Density: {dpi}dpi.");

            this.UserState = Properties.Resources.ConversionStateReadDocument;

            if (this.pageCount == 0)
            {
                // The output files come from another job: the pages have not been counted by the preparation.
                this.pageCount = ConversionJob_ImageMagick.GetPdfPageCount(this.InputFilePath);
            }

            if (this.pageCount > this.OutputFilePaths.Length)
            {
                // Some pages would overwrite each other.
                this.ConversionFailed($"The document has {this.pageCount} pages but {this.OutputFilePaths.Length} were expected.");
                return;
            }

            this.UserState = Properties.Resources.ConversionStateConversion;
            this.StepProgress = string.Format(Properties.Resources.ProgressPages, 0, this.pageCount);

            // Convert small batches of pages in parallel, rather than loading the whole document in memory.
            // The memory used by a page depends on the square of the resolution: read less pages at once when it is high.
            float highDpiFactor = Math.Max(1f, (dpi * dpi) / (HighPdfDpi * HighPdfDpi));
            int maximumBatchSize = Math.Max(1, (int)(MaximumPdfBatchSize / highDpiFactor));
            int batchSize = Math.Max(1, Math.Min(maximumBatchSize, this.pageCount / PdfWorkerCount));
            int workerCount = PdfWorkerCount;

            // ImageMagick copies the whole file each time some pages are read: use less but bigger batches when the file is huge.
            long fileSize = new System.IO.FileInfo(this.InputFilePath).Length;
            int minimumBatchSize = (int)Math.Min(MaximumPdfBatchSizeForHugeFiles / highDpiFactor, (fileSize * this.pageCount) / MaximumPdfCopiedSize);
            if (minimumBatchSize > batchSize)
            {
                batchSize = minimumBatchSize;
                workerCount = Math.Min(2, workerCount);
            }

            int nextPageIndex = 0;
            int convertedPageCount = 0;
            Exception firstException = null;
            object batchLock = new object();

            void ConvertBatches()
            {
                while (true)
                {
                    // The workers are shared between all the conversions.
                    PdfWorkers.Wait();
                    try
                    {
                        int firstPageIndex;
                        lock (batchLock)
                        {
                            if (firstException != null || this.State == ConversionState.Failed || nextPageIndex >= this.pageCount)
                            {
                                return;
                            }

                            firstPageIndex = nextPageIndex;
                            nextPageIndex += batchSize;
                        }

                        int count = Math.Min(batchSize, this.pageCount - firstPageIndex);
                        this.ConvertPdfPages(dpi, firstPageIndex, count, () =>
                        {
                            lock (batchLock)
                            {
                                convertedPageCount++;
                                this.CurrentOutputFilePathIndex = convertedPageCount;
                                this.StepProgress = string.Format(Properties.Resources.ProgressPages, convertedPageCount, this.pageCount);
                                this.Progress = convertedPageCount / (float)this.pageCount;
                            }
                        });
                    }
                    catch (Exception exception)
                    {
                        Debug.Log(exception.ToString());
                        lock (batchLock)
                        {
                            firstException = firstException ?? exception;
                        }
                    }
                    finally
                    {
                        PdfWorkers.Release();
                    }
                }
            }

            Thread[] threads = new Thread[Math.Min(workerCount, (this.pageCount + batchSize - 1) / batchSize)];
            for (int index = 0; index < threads.Length; index++)
            {
                threads[index] = Helpers.InstantiateThread("PdfPagesThread", ConvertBatches);
                threads[index].Start();
            }

            foreach (Thread thread in threads)
            {
                thread.Join();
            }

            if (firstException != null)
            {
                this.ConversionFailed(firstException.Message);
            }
        }

        private void ConvertPdfPages(float dpi, int firstPageIndex, int count, Action onPageConverted)
        {
            MagickReadSettings settings = new MagickReadSettings
            {
                Density = new Density(dpi),
                FrameIndex = (uint)firstPageIndex,
                FrameCount = (uint)count
            };

            using (MagickImageCollection images = new MagickImageCollection())
            {
                images.Read(this.InputFilePath, settings);
                if (images.Count != count)
                {
                    throw new Exception($"Can't read the pages {firstPageIndex + 1} to {firstPageIndex + count} of the document.");
                }

                for (int index = 0; index < count; index++)
                {
                    if (this.State == ConversionState.Failed)
                    {
                        return;
                    }

                    Debug.Log($"Write page {firstPageIndex + index + 1}/{this.pageCount}.");
                    this.ConvertImage((MagickImage)images[index], this.OutputFilePaths[firstPageIndex + index], isPdfPage: true);
                    onPageConverted();
                }
            }
        }

        private void ConvertImage(MagickImage image, string outputFilePath, bool isPdfPage = false)
        {
            image.Progress += this.Image_Progress;

            // The scale of the pdf pages is applied by the density.
            if (!isPdfPage && this.ConversionPreset.IsRelevantSetting(ConversionPreset.ConversionSettingKeys.ImageScale))
            {
                float scaleFactor = this.ConversionPreset.GetSettingsValue<float>(ConversionPreset.ConversionSettingKeys.ImageScale);
                if (Math.Abs(scaleFactor - 1f) >= 0.005f)
                {
                    Debug.Log($"Apply scale factor: {scaleFactor * 100}%.");

                    if (this.scaledSize != null)
                    {
                        image.Scale(this.scaledSize);
                    }
                    else
                    {
                        image.Scale(new Percentage(scaleFactor * 100f));
                    }
                }
            }

            if (this.ConversionPreset.IsRelevantSetting(ConversionPreset.ConversionSettingKeys.ImageRotation))
            {
                float rotateAngleInDegrees = this.ConversionPreset.GetSettingsValue<float>(ConversionPreset.ConversionSettingKeys.ImageRotation);
                if (Math.Abs(rotateAngleInDegrees - 0f) >= 0.05f)
                {
                    Debug.Log($"Apply rotation: {rotateAngleInDegrees}°.");

                    // ImageMagick rotates clockwise for positive angles, the app expects
                    // counter-clockwise (video path uses ffmpeg transpose=2 for 90°).
                    image.Rotate(-rotateAngleInDegrees);
                }
            }

            if (this.ConversionPreset.IsRelevantSetting(ConversionPreset.ConversionSettingKeys.ImageClampSizePowerOf2))
            {
                bool clampSizeToPowerOf2 = this.ConversionPreset.GetSettingsValue<bool>(ConversionPreset.ConversionSettingKeys.ImageClampSizePowerOf2);
                if (clampSizeToPowerOf2)
                {
                    uint referenceSize = System.Math.Min(image.Width, image.Height);
                    uint size = 2;
                    while (size * 2 <= referenceSize)
                    {
                        size *= 2;
                    }

                    Debug.Log($"Clamp size to the nearest power of 2 size (from {image.Width}x{image.Height} to {size}x{size}).");

                    image.Scale(size, size);
                }
            }

            if (this.ConversionPreset.IsRelevantSetting(ConversionPreset.ConversionSettingKeys.ImageMaximumSize))
            {
                uint maximumSize = this.ConversionPreset.GetSettingsValue<uint>(ConversionPreset.ConversionSettingKeys.ImageMaximumSize);
                if (maximumSize > 0)
                {
                    uint width = System.Math.Min(image.Width, maximumSize);
                    uint height = System.Math.Min(image.Height, maximumSize);

                    Debug.Log($"Clamp size to maximum size of {width}x{width} (from {image.Width}x{image.Height} to {width}x{height}).");

                    image.Scale(width, height);
                }
            }

            Debug.Log($"Convert image (output: {outputFilePath}).");
            switch (this.ConversionPreset.OutputType)
            {
                case OutputType.Avif:
                    image.Quality = this.ConversionPreset.GetSettingsValue<uint>(ConversionPreset.ConversionSettingKeys.ImageQuality);
                    break;

                case OutputType.Png:
                    // http://stackoverflow.com/questions/27267073/imagemagick-lossless-max-compression-for-png
                    // It is slow for a small gain with the pages of a document. It is lossless in both cases.
                    image.Quality = isPdfPage ? 75u : 95u;
                    break;

                case OutputType.Jpg:
                    image.Quality = this.ConversionPreset.GetSettingsValue<uint>(ConversionPreset.ConversionSettingKeys.ImageQuality);
                    break;

                case OutputType.Pdf:
                    Debug.Log($"Density: {BaseDpiForPdfConversion}dpi.");
                    image.Density = new Density(BaseDpiForPdfConversion);
                    break;

                case OutputType.Webp:
                    image.Quality = this.ConversionPreset.GetSettingsValue<uint>(ConversionPreset.ConversionSettingKeys.ImageQuality);
                    break;

                default:
                    this.ConversionFailed(string.Format(Properties.Resources.ErrorUnsupportedOutputFormat, this.ConversionPreset.OutputType));
                    image.Progress -= this.Image_Progress;
                    return;
            }

            image.Write(outputFilePath);
            image.Progress -= this.Image_Progress;
        }

        private void Image_Progress(object sender, ProgressEventArgs eventArgs)
        {
            if (this.CancelIsRequested)
            {
                eventArgs.Cancel = true;
                return;
            }

            if (!this.isInputFilePdf)
            {
                this.Progress = (float)eventArgs.Progress.ToDouble() / 100f;
            }
        }
    }
}
