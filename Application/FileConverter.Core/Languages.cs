// <copyright file="Languages.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;

    public static class Languages
    {
        /// <summary>
        /// Get the cultures that have a translation next to the application.
        /// </summary>
        public static IEnumerable<CultureInfo> GetSupportedCultures()
        {
            string resources = typeof(Languages).Assembly.GetName().Name + ".resources.dll";

            // Look for the folders: CultureInfo.GetCultures doesn't contain some valid names, like zh-CN.
            foreach (string folder in Directory.GetDirectories(AppContext.BaseDirectory))
            {
                if (File.Exists(Path.Combine(folder, resources)))
                {
                    yield return CultureInfo.GetCultureInfo(Path.GetFileName(folder));
                }
            }
        }

        /// <summary>
        /// Use a language in the current thread and in the ones that will be created.
        /// </summary>
        public static void Activate(CultureInfo culture)
        {
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = culture;
            CultureInfo.DefaultThreadCurrentCulture = culture;
            CultureInfo.DefaultThreadCurrentUICulture = culture;
        }
    }
}
