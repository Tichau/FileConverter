// <copyright file="TemporaryFile.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.Engines
{
    using System;
    using System.IO;

    using FileConverter.Diagnostics;

    /// <summary>
    /// The path of an intermediate file, deleted when it is not needed anymore, even if the conversion fails.
    /// </summary>
    internal sealed class TemporaryFile : IDisposable
    {
        public TemporaryFile(string name)
        {
            this.Path = PathHelpers.ReserveTemporaryPath(name);
        }

        public string Path { get; }

        public void Dispose()
        {
            try
            {
                File.Delete(this.Path);
            }
            catch (Exception exception)
            {
                Debug.Log($"Can't delete intermediate file '{this.Path}': {exception.Message}");
            }
        }
    }
}
