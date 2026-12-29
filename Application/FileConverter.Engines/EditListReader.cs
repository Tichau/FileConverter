// <copyright file="EditListReader.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.Engines
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;

    /// <summary>
    /// Read the edit lists of the mov, mp4 and 3gp files. They tell which part of each track is played, so a video can be trimmed
    /// without removing anything from the file.
    /// </summary>
    internal static class EditListReader
    {
        // The first and the last frames can be a bit shifted when nothing is hidden.
        private const double Tolerance = 0.2;

        /// <summary>
        /// Check whether a part of an audio or video track is hidden, moved or repeated.
        /// </summary>
        /// <exception cref="InvalidDataException">The structure of the file is not supported.</exception>
        public static bool HasEditedTrack(string path)
        {
            using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (BinaryReader reader = new BinaryReader(stream))
            {
                Box movie = Find(reader, new Box { Start = 0, End = stream.Length }, "moov");
                double movieTimescale = ReadHeader(reader, Find(reader, movie, "mvhd"), out _);

                int trackCount = 0;
                foreach (Box track in ReadBoxes(reader, movie))
                {
                    if (track.Type != "trak")
                    {
                        continue;
                    }

                    Box media = Find(reader, track, "mdia");
                    stream.Position = Find(reader, media, "hdlr").Start + 8;
                    string handler = ReadType(reader);
                    if (handler != "vide" && handler != "soun")
                    {
                        continue;
                    }

                    trackCount++;
                    double mediaTimescale = ReadHeader(reader, Find(reader, media, "mdhd"), out double mediaDuration);
                    if (IsEdited(reader, track, movieTimescale, mediaTimescale, mediaDuration))
                    {
                        return true;
                    }
                }

                if (trackCount == 0)
                {
                    throw new InvalidDataException("No track found.");
                }

                return false;
            }
        }

        private static bool IsEdited(BinaryReader reader, Box track, double movieTimescale, double mediaTimescale, double mediaDuration)
        {
            foreach (Box edits in ReadBoxes(reader, track))
            {
                if (edits.Type != "edts")
                {
                    continue;
                }

                reader.BaseStream.Position = Find(reader, edits, "elst").Start;
                bool is64Bits = ReadUInt32(reader) >> 24 == 1;
                uint count = ReadUInt32(reader);
                int playedPartCount = 0;
                for (uint index = 0; index < count; index++)
                {
                    double duration = (is64Bits ? ReadInt64(reader) : ReadUInt32(reader)) / movieTimescale;
                    long mediaTime = is64Bits ? ReadInt64(reader) : (int)ReadUInt32(reader);
                    uint rate = ReadUInt32(reader);
                    if (mediaTime == -1)
                    {
                        // Only a delay before the track.
                        continue;
                    }

                    double start = mediaTime / mediaTimescale;

                    // The durations are not known in the header of the fragmented files.
                    bool isShorter = duration > 0 && mediaDuration > 0 && mediaDuration - start - duration > Tolerance;
                    playedPartCount++;
                    if (playedPartCount > 1 || start > Tolerance || isShorter || rate != 0x10000)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>
        /// Read the timescale and the duration (in seconds) of a mvhd or mdhd box.
        /// </summary>
        private static double ReadHeader(BinaryReader reader, Box header, out double duration)
        {
            reader.BaseStream.Position = header.Start;
            bool is64Bits = ReadUInt32(reader) >> 24 == 1;
            reader.BaseStream.Position += is64Bits ? 16 : 8;
            uint timescale = ReadUInt32(reader);
            if (timescale == 0)
            {
                throw new InvalidDataException("Invalid timescale.");
            }

            long rawDuration = is64Bits ? ReadInt64(reader) : ReadUInt32(reader);
            bool isUnknown = rawDuration < 0 || (!is64Bits && rawDuration == uint.MaxValue);
            duration = isUnknown ? 0 : rawDuration / (double)timescale;
            return timescale;
        }

        private static Box Find(BinaryReader reader, Box parent, string type)
        {
            foreach (Box box in ReadBoxes(reader, parent))
            {
                if (box.Type == type)
                {
                    return box;
                }
            }

            throw new InvalidDataException($"Box {type} not found.");
        }

        private static IEnumerable<Box> ReadBoxes(BinaryReader reader, Box parent)
        {
            long position = parent.Start;
            while (position + 8 <= parent.End)
            {
                reader.BaseStream.Position = position;
                long size = ReadUInt32(reader);
                string type = ReadType(reader);
                if (size == 1)
                {
                    size = ReadInt64(reader);
                }
                else if (size == 0)
                {
                    size = parent.End - position;
                }

                long start = reader.BaseStream.Position;
                if (size < start - position || size > parent.End - position)
                {
                    throw new InvalidDataException($"Invalid size of the box {type}.");
                }

                position += size;
                yield return new Box { Type = type, Start = start, End = position };
            }
        }

        private static string ReadType(BinaryReader reader) => Encoding.ASCII.GetString(ReadBytes(reader, 4));

        private static uint ReadUInt32(BinaryReader reader)
        {
            byte[] bytes = ReadBytes(reader, 4);
            return ((uint)bytes[0] << 24) | ((uint)bytes[1] << 16) | ((uint)bytes[2] << 8) | bytes[3];
        }

        private static long ReadInt64(BinaryReader reader)
        {
            ulong high = ReadUInt32(reader);
            return (long)((high << 32) | ReadUInt32(reader));
        }

        private static byte[] ReadBytes(BinaryReader reader, int count)
        {
            byte[] bytes = reader.ReadBytes(count);
            if (bytes.Length != count)
            {
                throw new EndOfStreamException();
            }

            return bytes;
        }

        private struct Box
        {
            public string Type;

            public long Start;

            public long End;
        }
    }
}
