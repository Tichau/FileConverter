// <copyright file="OfficeInterop.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.ConversionJobs
{
    using System;
    using System.Runtime.InteropServices;

    /// <summary>
    /// Control the Office applications by the name of their methods, so that no interop library is needed and every version works.
    /// </summary>
    internal static class OfficeInterop
    {
        // Values of the enumerations of Office.
        public const int WordAlertsNone = 0;
        public const int WordDoNotSaveChanges = 0;
        public const int WordExportFormatPdf = 17;
        public const int WordExportOptimizeForPrint = 0;
        public const int WordExportAllDocument = 0;
        public const int WordExportDocumentContent = 0;
        public const int WordExportCreateHeadingBookmarks = 1;
        public const int WordStatisticPages = 2;
        public const int ExcelTypePdf = 0;
        public const int PowerPointSaveAsPdf = 32;
        public const int True = -1;
        public const int False = 0;

        public static dynamic CreateApplication(string name)
        {
            return Activator.CreateInstance(Type.GetTypeFromProgID($"{name}.Application", throwOnError: true));
        }

        /// <summary>
        /// The process of the application only ends when nothing references it, including the documents it returned.
        /// </summary>
        public static void Release(object application)
        {
            // Not FinalReleaseComObject: the conversions of PowerPoint documents share the same object.
            Marshal.ReleaseComObject(application);
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
    }
}