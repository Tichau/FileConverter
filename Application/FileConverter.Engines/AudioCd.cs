// <copyright file="AudioCd.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.Engines
{
    using System;
    using System.Buffers.Binary;
    using System.IO;
    using System.Runtime.InteropServices;
    using System.Text;

    using Microsoft.Win32.SafeHandles;

    /// <summary>
    /// Reads the tracks of an audio CD, with the control codes of ntddcdrm.h and ntddstor.h.
    /// </summary>
    internal sealed class AudioCd : IDisposable
    {
        internal const int AudioSectorSize = 2352;

        // CDROM_TOC is 804 bytes long, but some adapters only accept the multiples of 8.
        internal const int TocSize = 808;

        private const int TocEntrySize = 8;
        private const int SectorsPerSecond = 75;

        // The sector 0 is two seconds after the beginning of the disc.
        private const int FirstSectorOffset = 2 * SectorsPerSecond;

        // About 30 KB, because the drives limit the size of a read.
        private const int SectorsPerRead = 13;

        // The end of the first session and the beginning of the second one, on the discs that also contain data.
        private const int SessionGapSectorCount = 11400;

        // The position of a sector is given as if it contained data, even for the audio ones.
        private const int DataSectorSize = 2048;

        private const uint GenericRead = 0x80000000;
        private const uint ShareReadWrite = 3;
        private const uint OpenExisting = 3;

        private const uint IoctlCheckVerify = 0x2D4800;
        private const uint IoctlMediaRemoval = 0x2D4804;
        private const uint IoctlReadToc = 0x24000;
        private const uint IoctlGetLastSession = 0x24038;
        private const uint IoctlRawRead = 0x2403E;
        private const int TrackModeCdda = 2;

        private readonly SafeFileHandle handle;
        private bool isLocked;

        private AudioCd(SafeFileHandle handle)
        {
            this.handle = handle;
        }

        /// <summary>
        /// Opens the drive, or returns null when Windows refuses it.
        /// </summary>
        public static AudioCd Open(char driveLetter)
        {
            SafeFileHandle handle = CreateFile($@"\\.\{driveLetter}:", GenericRead, ShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
            if (handle.IsInvalid)
            {
                handle.Dispose();
                return null;
            }

            return new AudioCd(handle);
        }

        /// <summary>
        /// Gives the first sector and the number of sectors of a track.
        /// </summary>
        /// <param name="secondSessionTrack">The first track of the second session, or 0.</param>
        /// <returns>False when the disc doesn't have this track.</returns>
        internal static bool TryFindTrack(ReadOnlySpan<byte> toc, int track, int secondSessionTrack, out int firstSector, out int sectorCount)
        {
            int firstTrack = toc[2];
            int lastTrack = toc[3];
            firstSector = 0;
            sectorCount = 0;
            if (track < firstTrack || track > lastTrack)
            {
                return false;
            }

            // The entry after the last track is the end of the disc.
            firstSector = GetSector(toc, track - firstTrack);
            sectorCount = GetSector(toc, track - firstTrack + 1) - firstSector;
            if (track + 1 == secondSessionTrack)
            {
                sectorCount -= SessionGapSectorCount;
            }

            return sectorCount > 0;
        }

        internal static void WriteWavHeader(Stream stream, uint audioSize)
        {
            const int SampleRate = 44100;
            const short ChannelCount = 2;
            const short BlockAlign = ChannelCount * sizeof(short);

            using (BinaryWriter writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true))
            {
                writer.Write("RIFF"u8);
                writer.Write(audioSize + 36);
                writer.Write("WAVEfmt "u8);
                writer.Write(16);
                writer.Write((short)1); // PCM
                writer.Write(ChannelCount);
                writer.Write(SampleRate);
                writer.Write(SampleRate * BlockAlign);
                writer.Write(BlockAlign);
                writer.Write((short)16); // Bits per sample
                writer.Write("data"u8);
                writer.Write(audioSize);
            }
        }

        /// <summary>
        /// Prevents the ejection of the disc until the end of the extraction, and reads its tracks.
        /// </summary>
        /// <returns>The table of contents, or null when the drive has no readable disc.</returns>
        public byte[] LockAndReadToc()
        {
            byte[] toc = new byte[TocSize];
            this.isLocked = this.Control(IoctlCheckVerify, null, null) && this.Control(IoctlMediaRemoval, new byte[] { 1 }, null);
            return this.isLocked && this.Control(IoctlReadToc, null, toc) ? toc : null;
        }

        /// <summary>
        /// Reads the number of the first track of the second session. Returns 0 when the disc doesn't have exactly two sessions: the gaps
        /// are different after the other sessions, and it is better to fail to read a gap than to lose the end of a track.
        /// </summary>
        public int ReadSecondSessionTrack()
        {
            byte[] session = new byte[16]; // CDROM_TOC_SESSION_DATA, that is 12 bytes long: see TocSize.
            return this.Control(IoctlGetLastSession, null, session) && session[3] == 2 ? session[4 + 2] : 0;
        }

        /// <summary>
        /// Writes a wav file with the content of a track.
        /// </summary>
        /// <param name="reportProgress">Called after each read with the progress, between 0 and 1. It can throw to stop the extraction.</param>
        /// <returns>False when a part of the track can't be read.</returns>
        public bool Extract(int firstSector, int sectorCount, Stream wav, Action<float> reportProgress)
        {
            WriteWavHeader(wav, (uint)sectorCount * AudioSectorSize);

            byte[] buffer = new byte[SectorsPerRead * AudioSectorSize];
            byte[] request = new byte[16]; // RAW_READ_INFO
            for (int done = 0; done < sectorCount;)
            {
                int count = Math.Min(SectorsPerRead, sectorCount - done);
                BinaryPrimitives.WriteInt64LittleEndian(request, (long)(firstSector + done) * DataSectorSize);
                BinaryPrimitives.WriteInt32LittleEndian(request.AsSpan(8), count);
                BinaryPrimitives.WriteInt32LittleEndian(request.AsSpan(12), TrackModeCdda);

                int size = count * AudioSectorSize;
                if (!DeviceIoControl(this.handle, IoctlRawRead, request, request.Length, buffer, size, out int readSize, IntPtr.Zero) || readSize != size)
                {
                    return false;
                }

                wav.Write(buffer, 0, size);
                done += count;
                reportProgress((float)done / sectorCount);
            }

            return true;
        }

        public void Dispose()
        {
            if (this.isLocked)
            {
                this.Control(IoctlMediaRemoval, new byte[] { 0 }, null);
            }

            this.handle.Dispose();
        }

        private static int GetSector(ReadOnlySpan<byte> toc, int index)
        {
            // The last three bytes of an entry are the minutes, the seconds and the frames.
            ReadOnlySpan<byte> entry = toc.Slice(4 + (index * TocEntrySize), TocEntrySize);
            return (((entry[5] * 60) + entry[6]) * SectorsPerSecond) + entry[7] - FirstSectorOffset;
        }

        private bool Control(uint code, byte[] input, byte[] output)
        {
            return DeviceIoControl(this.handle, code, input, input?.Length ?? 0, output, output?.Length ?? 0, out _, IntPtr.Zero);
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(string fileName, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeviceIoControl(SafeFileHandle device, uint code, [In] byte[] input, int inputSize, [Out] byte[] output, int outputSize, out int returnedSize, IntPtr overlapped);
    }
}
