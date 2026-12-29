// The tests of the queue measure durations, and some tests check which programs are running.
[assembly: Xunit.CollectionBehavior(DisableTestParallelization = true)]

namespace FileConverter.Tests
{
    using System;
    using System.IO;
    using System.Runtime.CompilerServices;

    /// <summary>
    /// The files of one test, deleted at the end.
    /// </summary>
    internal sealed class TestFolder : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("FileConverter-tests-").FullName;

        /// <summary>
        /// Don't write the logs with the ones of the user.
        /// </summary>
        [ModuleInitializer]
        public static void IsolateUserData() => Environment.SetEnvironmentVariable("FILECONVERTER_DATA_FOLDER", System.IO.Path.Combine(AppContext.BaseDirectory, "UserData"));

        // Not in the folder of the tests, where the files of its .NET would be mixed with the ones of the application.
        public static string StuckProgramPath
        {
            get
            {
                string configuration = AppContext.BaseDirectory.Contains($"{System.IO.Path.DirectorySeparatorChar}Release{System.IO.Path.DirectorySeparatorChar}") ? "Release" : "Debug";
                string root = AppContext.BaseDirectory.Substring(0, AppContext.BaseDirectory.IndexOf(@"\Tests\", StringComparison.OrdinalIgnoreCase));
                return System.IO.Path.Combine(root, "Tests", "StuckProgram", "bin", "x64", configuration, "net10.0", "StuckProgram.exe");
            }
        }

        public string this[string name] => System.IO.Path.Combine(this.Path, name);

        public string Create(string name, string content = "input")
        {
            File.WriteAllText(this[name], content);
            return this[name];
        }

        public void Dispose() => Directory.Delete(this.Path, true);
    }
}
