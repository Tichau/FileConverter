// <copyright file="UserData.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter
{
    using System;
    using System.IO;

    /// <summary>
    /// The files of the user. The extension reads the settings too, see its own PathHelpers.
    /// </summary>
    public static class UserData
    {
        public static string SettingsPath => Path.Combine(Folder, "Settings.user.xml");

        public static string DefaultSettingsPath => Path.Combine(AppContext.BaseDirectory, "Settings.default.xml");

        public static string Folder
        {
            get
            {
                // Set by the tests, to not modify the settings of the user.
                string path = Environment.GetEnvironmentVariable("FILECONVERTER_DATA_FOLDER");
                if (string.IsNullOrEmpty(path))
                {
                    path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FileConverter");
                }

                Directory.CreateDirectory(path);
                return path;
            }
        }
    }
}
