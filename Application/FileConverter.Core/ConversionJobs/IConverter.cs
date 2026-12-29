// <copyright file="IConverter.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.ConversionJobs
{
    using System;

    /// <summary>
    /// Converts one file. An instance is created for each job, and called from a single thread.
    /// </summary>
    public interface IConverter : IDisposable
    {
        /// <summary>
        /// Gets the category of the conversion, used to limit the number of simultaneous conversions.
        /// </summary>
        ConversionJobCategory Category { get; }

        bool CanCancel { get; }

        /// <summary>
        /// Gets a value indicating whether the file has to be opened to count the output files. The queue then prepares the job only when it
        /// starts, rather than opening every document before the first conversion.
        /// </summary>
        bool IsPreparationSlow { get; }

        /// <summary>
        /// Gets a value indicating whether the input file can be moved or deleted after the conversion.
        /// </summary>
        bool CanRemoveInput { get; }

        /// <summary>
        /// Count the files that the conversion will create, for example one for each page of a document.
        /// </summary>
        int CountOutputFiles(string inputPath);

        /// <summary>
        /// Convert the file. The output files don't exist yet, and are deleted by the caller when an exception is thrown.
        /// </summary>
        /// <exception cref="ConversionException">The conversion failed, with a message for the user.</exception>
        void Convert(ConversionContext context);
    }

    public interface IConverterFactory
    {
        IConverter Create(ConversionPreset preset, string inputPath);
    }

    /// <summary>
    /// A failure explained to the user by its message.
    /// </summary>
    public class ConversionException : Exception
    {
        public ConversionException(string message) : base(message)
        {
        }
    }
}
