// <copyright file="OfficeInterop.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.Engines
{
    using System;
    using System.Runtime.InteropServices;

    using FileConverter.ConversionJobs;
    using FileConverter.Diagnostics;

    using Microsoft.Win32;

    /// <summary>
    /// Controls the Office applications by the name of their methods, so that no interop library is needed and every version works.
    /// </summary>
    public static class OfficeInterop
    {
        // Values of MsoTriState, used by PowerPoint instead of the booleans.
        internal const int True = -1;
        internal const int False = 0;

        /// <summary>
        /// Check whether an Office application is installed on the computer.
        /// </summary>
        public static bool IsInstalled(OfficeApplication application)
        {
            string executable = application switch
            {
                OfficeApplication.Word => "winword.exe",
                OfficeApplication.PowerPoint => "powerpnt.exe",
                OfficeApplication.Excel => "excel.exe",
                _ => null,
            };

            return executable != null && (IsRegistered(Registry.CurrentUser, executable) || IsRegistered(Registry.LocalMachine, executable));
        }

        internal static dynamic CreateApplication(OfficeApplication application)
        {
            Debug.Log($"Start {application}.");
            try
            {
                return Activator.CreateInstance(Type.GetTypeFromProgID($"{application}.Application", throwOnError: true));
            }
            catch (Exception exception)
            {
                Debug.Log(exception.ToString());
                throw new ConversionException(Properties.Resources.ErrorUnableToUseMicrosoftOffice);
            }
        }

        /// <summary>
        /// The process of the application only ends when nothing references it, including the documents it returned.
        /// </summary>
        internal static void Release(object application)
        {
            // Not FinalReleaseComObject: the conversions of PowerPoint documents share the same object.
            Marshal.ReleaseComObject(application);
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        /// <summary>
        /// Execute an action that should not prevent the next ones, like closing a document that could already be closed.
        /// </summary>
        internal static void Try(string description, Action action)
        {
            try
            {
                action();
            }
            catch (Exception exception)
            {
                Debug.Log($"Can't {description}: {exception}.");
            }
        }

        private static bool IsRegistered(RegistryKey root, string executable)
        {
            using (RegistryKey key = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\App Paths\" + executable))
            {
                return !string.IsNullOrEmpty(key?.GetValue(string.Empty) as string);
            }
        }
    }
}
