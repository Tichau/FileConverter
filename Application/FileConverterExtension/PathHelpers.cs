// <copyright file="FileConverterExtension.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverterExtension
{
    using System.IO;
    using Microsoft.Win32;

    public static class PathHelpers
    {
        public static string UserSettingsFilePath => Path.Combine(PathHelpers.GetUserDataFolderPath, "Settings.user.xml");

        public static string DefaultSettingsFilePath
        {
            get
            {
#if !NETFRAMEWORK
                // This file is also compiled in the application.
                return Path.Combine(System.AppContext.BaseDirectory, "Settings.default.xml");
#else
                string pathToFileConverterExecutable = PathHelpers.FileConverterPath;
                if (string.IsNullOrEmpty(pathToFileConverterExecutable))
                {
                    return null;
                }

                return Path.Combine(Path.GetDirectoryName(pathToFileConverterExecutable), "Settings.default.xml");
#endif
            }
        }

        // Read again each time: the explorer keeps this extension loaded during the upgrades, and they delete then create the registry key. A
        // key kept open would stay the deleted one, without any value.
        public static string FileConverterPath => PathHelpers.GetRegistryValue("Path");

        public static string GetRegistryValue(string name)
        {
            using (RegistryKey registryKey = Registry.CurrentUser.OpenSubKey(@"Software\FileConverter"))
            {
                return registryKey?.GetValue(name) as string;
            }
        }

        public static string GetUserDataFolderPath
        {
            get
            {
                // Set by the tests, to not modify the settings of the user.
                string path = System.Environment.GetEnvironmentVariable("FILECONVERTER_DATA_FOLDER");
                if (string.IsNullOrEmpty(path))
                {
                    path = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "FileConverter");
                }

                if (!Directory.Exists(path))
                {
                    Directory.CreateDirectory(path);
                }

                return path;
            }
        }
    }
}
