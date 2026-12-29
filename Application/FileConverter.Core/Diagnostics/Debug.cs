// <copyright file="Debug.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.Diagnostics
{
    using System;
    using System.Collections.Generic;
    using System.ComponentModel;
    using System.Diagnostics;
    using System.IO;
    using System.Linq;
    using System.Threading;

    public static class Debug
    {
        private static readonly string diagnosticsFolderPath;
        private static readonly Dictionary<int, DiagnosticsData> diagnosticsDataById = new Dictionary<int, DiagnosticsData>();
        private static int threadCount = 0;
        private static readonly int mainThreadId = 0;

        static Debug()
        {
            Debug.mainThreadId = Thread.CurrentThread.ManagedThreadId;

            string path = UserData.Folder;

            // Delete old diagnostics folder (1 day).
            DateTime expirationDate = DateTime.Now.Subtract(new TimeSpan(1, 0, 0, 0));
            string[] diagnosticsDirectories = Directory.GetDirectories(path, "Diagnostics-*");
            for (int index = 0; index < diagnosticsDirectories.Length; index++)
            {
                string directory = diagnosticsDirectories[index];
                try
                {
                    DateTime creationTime = Directory.GetCreationTime(directory);
                    if (creationTime < expirationDate)
                    {
                        Directory.Delete(directory, true);
                    }
                }
                catch (Exception)
                {
                    // Used by another instance, still running or deleting it too. An exception here would prevent the application from starting.
                }
            }

            string diagnosticsFolderName = $"Diagnostics-{DateTime.Now.Hour}h{DateTime.Now.Minute}m{DateTime.Now.Second}s-{Process.GetCurrentProcess().Id}";
            
            Debug.diagnosticsFolderPath = Path.Combine(path, diagnosticsFolderName);
            Debug.diagnosticsFolderPath = PathHelpers.GenerateUniquePath(Debug.diagnosticsFolderPath);
            Directory.CreateDirectory(Debug.diagnosticsFolderPath);

            Debug.Log($"Diagnostics stored at path '{Debug.diagnosticsFolderPath}'");
        }

        /// <summary>
        /// Gets or sets the function that displays an error to the user.
        /// </summary>
        public static Action<string> ErrorDisplayer
        {
            get;
            set;
        }

        public static int FirstErrorCode
        {
            get;
            private set;
        }

        public static event EventHandler<PropertyChangedEventArgs> StaticPropertyChanged;

        public static DiagnosticsData[] Data => Debug.diagnosticsDataById.Values.ToArray();

        public static void Log(string message)
        {
            Debug.LogInternal(error: false, message, ConsoleColor.White);
        }

        public static void Assert(bool condition)
        {
            if (!condition)
            {
                LogError("Assertion failed");
            }
        }

        public static void Assert(bool condition, string message)
        {
            if (!condition)
            {
                LogError(message);
            }
        }

        public static void LogError(string message)
        {
            Debug.ErrorDisplayer?.Invoke(message);

            Debug.LogInternal(error: true, $"Error: {message}", ConsoleColor.Red);
        }

        public static void LogError(int errorCode, string message)
        {
            if (Debug.FirstErrorCode == 0)
            {
                Debug.FirstErrorCode = errorCode;
            }

            Debug.LogError($"{message} (code 0x{errorCode:X})");
        }

        public static void Release()
        {
            Debug.Log("Diagnostics manager released correctly.");

            lock (Debug.diagnosticsDataById)
            {
                foreach (KeyValuePair<int, DiagnosticsData> kvp in Debug.diagnosticsDataById)
                {
                    kvp.Value.Release();
                }

                Debug.diagnosticsDataById.Clear();
            }
        }

        private static void LogInternal(bool error, string log, ConsoleColor color)
        {
            DiagnosticsData diagnosticsData;

            Thread currentThread = Thread.CurrentThread;
            int threadId = currentThread.ManagedThreadId;

            // Display main thread logs in standard output.
            if (threadId == Debug.mainThreadId)
            {
                Console.ForegroundColor = color;
                if (error)
                {
                    Console.Error.WriteLine(log);
                }
                else
                {
                    Console.WriteLine(log);
                }

                Console.ResetColor();
            }

            lock (Debug.diagnosticsDataById)
            {
                if (!Debug.diagnosticsDataById.TryGetValue(threadId, out diagnosticsData))
                {
                    string threadName = Debug.threadCount > 0 ? $"{currentThread.Name} ({Debug.threadCount})" : "Application";
                    diagnosticsData = new DiagnosticsData(threadName);
                    diagnosticsData.Initialize(Debug.diagnosticsFolderPath, threadId);
                    Debug.diagnosticsDataById.Add(threadId, diagnosticsData);
                    Debug.threadCount++;

                    StaticPropertyChanged?.Invoke(null, new PropertyChangedEventArgs("Data"));
                }
            }

            diagnosticsData.Log(log);
        }
    }
}
