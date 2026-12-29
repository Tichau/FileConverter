// <copyright file="PdfMergeMode.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter
{
    /// <summary>
    /// How the pdf documents are merged. Blank pages can be added after a document, to print the next one on a new sheet.
    /// </summary>
    public enum PdfMergeMode
    {
        /// <summary>
        /// Convert each file separately.
        /// </summary>
        Off,

        NoBlankPage,

        /// <summary>
        /// For example, both sides of the sheets with 1 page per side.
        /// </summary>
        MultipleOf2,

        /// <summary>
        /// For example, both sides of the sheets with 2 pages per side.
        /// </summary>
        MultipleOf4,

        /// <summary>
        /// For example, both sides of the sheets with 4 pages per side.
        /// </summary>
        MultipleOf8,
    }
}
