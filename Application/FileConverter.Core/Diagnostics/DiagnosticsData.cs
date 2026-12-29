// <copyright file="DiagnosticsData.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.Diagnostics
{
    using System.ComponentModel;
    using System.IO;
    using System.Runtime.CompilerServices;
    using System.Text;

    public class DiagnosticsData : INotifyPropertyChanged
    {
        private readonly object logLock = new object();
        private readonly StringBuilder stringBuilder = new StringBuilder();
        private System.IO.TextWriter logFileWriter;
        private string name;

        public DiagnosticsData(string name)
        {
            this.Name = name;
        }

        public event PropertyChangedEventHandler PropertyChanged;

        public string Name
        {
            get => this.name;

            private set
            {
                this.name = value;
                this.OnPropertyChanged();
            }
        }

        public string Content
        {
            get
            {
                lock (this.logLock)
                {
                    return this.stringBuilder.ToString();
                }
            }
        }

        public void Initialize(string diagnosticsFolderPath, int id)
        {
            string path = Path.Combine(diagnosticsFolderPath, $"Diagnostics{id}.log");
            path = PathHelpers.GenerateUniquePath(path);
            this.logFileWriter = new StreamWriter(File.Open(path, FileMode.Create));

            this.Log($"{System.DateTime.Now.ToLongDateString()} {System.DateTime.Now.ToLongTimeString()}\n");
        }

        public void Release()
        {
            lock (this.logLock)
            {
                this.logFileWriter.Close();
                this.logFileWriter = null;
            }
        }

        public void Log(string log)
        {
            lock (this.logLock)
            {
                this.stringBuilder.AppendLine(log);

                // Conversions can still be running after the release of the diagnostics.
                this.logFileWriter?.WriteLine(log);
                this.logFileWriter?.Flush();
            }

            this.OnPropertyChanged(nameof(this.Content));
        }

        protected virtual void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChangedEventHandler handler = this.PropertyChanged;
            if (handler != null)
            {
                handler(this, new PropertyChangedEventArgs(propertyName));
            }
        }
    }
}