// <copyright file="ShellExtension.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter
{
    using System;
    using System.Diagnostics;
    using System.IO;
    using System.Threading.Tasks;

    using Debug = FileConverter.Diagnostics.Debug;

    /// <summary>
    /// Registers the context menu in the explorer, for the installer.
    /// </summary>
    public static class ShellExtension
    {
        public static bool Register(string path) => Execute("register", "/codebase", path);

        public static bool Unregister(string path) => Execute("unregister", "/unregister", path);

        /// <summary>
        /// The extension uses the .NET Framework: register it with the tool of this framework, that is included in Windows.
        /// </summary>
        private static bool Execute(string action, string option, string extensionPath)
        {
            if (!Application.IsInAdmininstratorPrivileges)
            {
                Debug.LogError($"File Converter needs administrator privileges to {action} the shell extension.");
                return false;
            }

            if (!File.Exists(extensionPath))
            {
                Debug.LogError($"Shell extension {extensionPath} does not exists.");
                return false;
            }

            Debug.Log($"Shell extension: {action} {extensionPath}.");

            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Microsoft.NET\Framework64\v4.0.30319\regasm.exe");
            ProcessStartInfo startInfo = new ProcessStartInfo(path, $"/nologo {option} \"{extensionPath}\"")
            {
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using (Process process = Process.Start(startInfo))
            {
                Task<string> error = process.StandardError.ReadToEndAsync();
                Debug.Log(process.StandardOutput.ReadToEnd());
                process.WaitForExit();
                if (process.ExitCode == 0)
                {
                    return true;
                }

                Debug.LogError(errorCode: 0x05, $"The registration of the extension failed: {error.Result}");
                return false;
            }
        }
    }
}
