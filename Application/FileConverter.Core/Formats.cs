// <copyright file="Formats.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter
{
    using System;
    using System.Collections.Generic;
    using System.Linq;

    public static class FormatCategories
    {
        public const string Audio = "Audio";
        public const string Video = "Video";
        public const string Image = "Image";
        public const string AnimatedImage = "Animated Image";
        public const string Document = "Document";
        public const string Misc = "Misc";
    }

    /// <summary>
    /// The Office application needed to read a file.
    /// </summary>
    public enum OfficeApplication
    {
        None,
        Word,
        Excel,
        PowerPoint,
    }

    /// <summary>
    /// The formats that can be read and written. To support a new one, add it here first.
    /// </summary>
    public static class Formats
    {
        // The support of xcf is too limited to be offered in the settings.
        private const string HiddenExtension = "xcf";

        private static readonly Dictionary<string, string> Categories = new Dictionary<string, string>();
        private static readonly Dictionary<string, OfficeApplication> OfficeFormats = new Dictionary<string, OfficeApplication>();
        private static readonly Dictionary<OutputType, string[]> InputCategories = new Dictionary<OutputType, string[]>();

        static Formats()
        {
            AddInputs(FormatCategories.Audio, "aac aiff ape cda flac m4a m4b mp3 oga ogg opus wav wma");
            AddInputs(FormatCategories.Video, "3gp 3gpp avi bik flv m4v mkv mov mp4 mpeg mpg ogv rm ts vob webm wmv");
            AddInputs(FormatCategories.Image, "arw avif bmp cr2 dds dng exr heic ico jfif jpeg jpg nef png psd raf svg tga tif tiff webp xcf");
            AddInputs(FormatCategories.AnimatedImage, "gif");
            AddInputs(FormatCategories.Document, "pdf");
            AddInputs(FormatCategories.Document, "doc docx odt", OfficeApplication.Word);
            AddInputs(FormatCategories.Document, "ods xls xlsx", OfficeApplication.Excel);
            AddInputs(FormatCategories.Document, "odp ppt pptx", OfficeApplication.PowerPoint);

            foreach (OutputType type in new[] { OutputType.Aac, OutputType.Flac, OutputType.Mp3, OutputType.Ogg, OutputType.Wav })
            {
                InputCategories.Add(type, new[] { FormatCategories.Audio, FormatCategories.Video });
            }

            foreach (OutputType type in new[] { OutputType.Avi, OutputType.Mkv, OutputType.Mp4, OutputType.Ogv, OutputType.Webm })
            {
                InputCategories.Add(type, new[] { FormatCategories.Video, FormatCategories.AnimatedImage });
            }

            foreach (OutputType type in new[] { OutputType.Avif, OutputType.Ico, OutputType.Jpg, OutputType.Png, OutputType.Webp })
            {
                InputCategories.Add(type, new[] { FormatCategories.Image, FormatCategories.Document, FormatCategories.AnimatedImage });
            }

            InputCategories.Add(OutputType.Gif, new[] { FormatCategories.Image, FormatCategories.Video, FormatCategories.AnimatedImage });
            InputCategories.Add(OutputType.Pdf, new[] { FormatCategories.Image, FormatCategories.Document });
        }

        /// <summary>
        /// Gets the extensions displayed in the settings.
        /// </summary>
        public static IEnumerable<string> InputExtensions => Categories.Keys.Where(extension => extension != HiddenExtension).OrderBy(extension => extension, StringComparer.Ordinal);

        /// <summary>
        /// Get the extension of a file, in lower case and without the dot.
        /// </summary>
        public static string GetExtension(string path) => System.IO.Path.GetExtension(path).TrimStart('.').ToLowerInvariant();

        public static string GetCategory(string extension) => Categories.TryGetValue(extension, out string category) ? category : FormatCategories.Misc;

        public static OfficeApplication GetOfficeApplication(string extension) => OfficeFormats.TryGetValue(extension, out OfficeApplication application) ? application : OfficeApplication.None;

        /// <summary>
        /// Check whether an output type can be created from an input category. The unknown formats are accepted, to be tolerant.
        /// </summary>
        public static bool IsCompatible(OutputType outputType, string inputCategory)
        {
            return inputCategory == FormatCategories.Misc || (InputCategories.TryGetValue(outputType, out string[] categories) && categories.Contains(inputCategory));
        }

        private static void AddInputs(string category, string extensions, OfficeApplication application = OfficeApplication.None)
        {
            foreach (string extension in extensions.Split(' '))
            {
                Categories.Add(extension, category);
                if (application != OfficeApplication.None)
                {
                    OfficeFormats.Add(extension, application);
                }
            }
        }
    }
}
