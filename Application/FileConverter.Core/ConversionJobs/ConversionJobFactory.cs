// <copyright file="ConversionJobFactory.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.ConversionJobs
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Linq;

    /// <summary>
    /// Creates the jobs of the files chosen by the user.
    /// </summary>
    public static class ConversionJobFactory
    {
        /// <summary>
        /// Create one job for each file, or a single one when the preset merges them.
        /// </summary>
        public static IEnumerable<ConversionJob> Create(ConversionPreset preset, IReadOnlyList<string> inputPaths, IConverterFactory converterFactory)
        {
            if (preset.MergesInputFiles && inputPaths.Count > 0)
            {
                string[] sortedPaths = SortByName(inputPaths);
                return new[] { new ConversionJob(preset, sortedPaths, converterFactory.Create(preset, sortedPaths[0])) };
            }

            return inputPaths.Select(path => new ConversionJob(preset, path, converterFactory.Create(preset, path)));
        }

        /// <summary>
        /// Windows Explorer gives the selected files in an order that depends on the clicks. Use the one of the names, with "2" before "10".
        /// </summary>
        private static string[] SortByName(IEnumerable<string> paths)
        {
            StringComparer comparer = StringComparer.Create(CultureInfo.CurrentCulture, CompareOptions.IgnoreCase | CompareOptions.NumericOrdering);
            return paths.OrderBy(Path.GetFileNameWithoutExtension, comparer).ThenBy(path => path, comparer).ToArray();
        }
    }
}
