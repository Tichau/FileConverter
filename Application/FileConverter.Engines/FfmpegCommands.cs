// <copyright file="FfmpegCommands.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.Engines
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;

    using FileConverter.ConversionJobs;
    using FileConverter.Diagnostics;

    using Keys = FileConverter.ConversionPreset.ConversionSettingKeys;

    /// <summary>
    /// One execution of ffmpeg.
    /// </summary>
    /// <param name="Name">What is displayed during the execution, null for the usual text.</param>
    /// <param name="Arguments">The command line.</param>
    internal sealed record FfmpegPass(string Name, string Arguments);

    /// <summary>
    /// Translate the presets into command lines. Nothing is executed here, so that everything can be tested.
    /// </summary>
    internal static class FfmpegCommands
    {
        /// <summary>
        /// The progress is written on the standard output, and each line of the log starts with its level.
        /// </summary>
        public const string BaseArguments = "-n -nostats -loglevel level+info -progress pipe:1";

        // This option are necessary to be able to read metadata on Windows. src: http://jonhall.info/how_to/create_id3_tags_using_ffmpeg
        private const string Mp3Metadata = "-id3v2_version 3 -write_id3v1 1";

        // AAC have no standard tag system, use ApeV2 (that are compatible). src: http://eolindel.free.fr/foobar/tags.shtml
        private const string AacMetadata = "-write_apetag 1";

        /// <param name="preset">The preset.</param>
        /// <param name="hardwareAcceleration">Only used by the H.264 videos.</param>
        /// <param name="input">The file to convert.</param>
        /// <param name="output">The file to create.</param>
        /// <param name="palette">An intermediate file, only used by the gif.</param>
        public static IReadOnlyList<FfmpegPass> Create(ConversionPreset preset, HardwareAccelerationMode hardwareAcceleration, string input, string output, string palette)
        {
            if (preset.GetSettingsValue<bool>(Keys.EnableFFMPEGCustomCommand))
            {
                // Custom command override other settings.
                return SinglePass(input, output, preset.GetSettingsValue<string>(Keys.FFMPEGCustomCommand));
            }

            int audioBitrate = preset.GetSettingsValue<int>(Keys.AudioBitrate);
            int videoQuality = preset.GetSettingsValue<int>(Keys.VideoQuality);
            switch (preset.OutputType)
            {
                case OutputType.Aac:
                    // https://trac.ffmpeg.org/wiki/Encode/AAC
                    return SinglePass(input, output, $"-c:a aac -q:a {AacQuality(audioBitrate)}", Channels(preset), AacMetadata);

                case OutputType.Avi:
                    // https://trac.ffmpeg.org/wiki/Encode/MPEG-4
                    // The quality is between 1 (highest) and 31 (lowest).
                    return SinglePass(input, output, $"-c:v mpeg4 -vtag xvid -qscale:v {31 - videoQuality}", Audio(preset, () => $"-c:a libmp3lame -qscale:a {Mp3Quality(audioBitrate)}"), Filter(preset), Mp3Metadata);

                case OutputType.Flac:
                    // http://taer-naguur.blogspot.fr/2013/11/flac-audio-encoding-with-ffmpeg.html
                    return SinglePass(input, output, "-compression_level 12", Channels(preset));

                case OutputType.Gif:
                    // http://blog.pkh.me/p/21-high-quality-gif-with-ffmpeg.html
                    string filters = JoinFilters(TransformFilters(preset, HardwareAccelerationMode.Off), $"fps={preset.GetSettingsValue<int>(Keys.VideoFramesPerSecond)}");
                    return new[]
                    {
                        new FfmpegPass("Indexing colors", Join(BaseArguments, $"-i \"{input}\"", $"-vf \"{filters},palettegen\"", $"\"{palette}\"")),
                        new FfmpegPass(null, Join(BaseArguments, $"-i \"{input}\" -i \"{palette}\" -lavfi \"{filters},paletteuse\"", $"\"{output}\"")),
                    };

                case OutputType.Ico:
                    return SinglePass(input, output);

                case OutputType.Mp3:
                    bool isConstant = preset.GetSettingsValue<EncodingMode>(Keys.AudioEncodingMode) == EncodingMode.Mp3CBR;
                    return SinglePass(input, output, "-codec:a libmp3lame", isConstant ? $"-b:a {audioBitrate}k" : $"-q:a {Mp3Quality(audioBitrate)}", Channels(preset), Mp3Metadata);

                case OutputType.Mkv:
                case OutputType.Mp4:
                    // https://trac.ffmpeg.org/wiki/Encode/H.264
                    // https://trac.ffmpeg.org/wiki/Encode/AAC
                    string decoder = hardwareAcceleration == HardwareAccelerationMode.CUDA ? "-hwaccel cuda -hwaccel_output_format cuda" : null;
                    string h264 = H264(hardwareAcceleration, preset.GetSettingsValue<VideoEncodingSpeed>(Keys.VideoEncodingSpeed), videoQuality);
                    return SinglePassWithDecoder(decoder, input, output, h264, Audio(preset, () => AacForVideo(audioBitrate)), Filter(preset, hardwareAcceleration));

                case OutputType.Ogg:
                    return SinglePass(input, output, $"-vn -codec:a libvorbis -qscale:a {VorbisQuality(audioBitrate)}", Channels(preset));

                case OutputType.Ogv:
                    // https://trac.ffmpeg.org/wiki/TheoraVorbisEncodingGuide
                    return SinglePass(input, output, $"-codec:v libtheora -qscale:v {videoQuality}", Audio(preset, () => $"-codec:a libvorbis -qscale:a {VorbisQuality(audioBitrate)}"), Filter(preset));

                case OutputType.Wav:
                    return SinglePass(input, output, $"-acodec {WavCodec(preset.GetSettingsValue<EncodingMode>(Keys.AudioEncodingMode))}", Channels(preset));

                case OutputType.Webm:
                    // https://trac.ffmpeg.org/wiki/Encode/VP9
                    // The quality is between 0 (highest) and 63 (lowest). Replace the maximum quality by a lossless compression.
                    string vp9 = videoQuality == 63 ? "-lossless 1" : $"-crf {63 - videoQuality} -b:v 0";
                    return SinglePass(input, output, $"-c:v libvpx-vp9 {vp9}", Audio(preset, () => $"-c:a libvorbis -qscale:a {VorbisQuality(audioBitrate)}"), Filter(preset));

                default:
                    throw new NotSupportedException($"ffmpeg is not used to create {preset.OutputType} files.");
            }
        }

        /// <summary>
        /// Get the audio encoder of the mp4 and mkv videos.
        /// </summary>
        public static string AacForVideo(int bitrate) => $"-c:a aac -qscale:a {AacQuality(bitrate)}";

        private static IReadOnlyList<FfmpegPass> SinglePass(string input, string output, params string[] encoder) => SinglePassWithDecoder(null, input, output, encoder);

        private static IReadOnlyList<FfmpegPass> SinglePassWithDecoder(string decoder, string input, string output, params string[] encoder)
        {
            return new[] { new FfmpegPass(null, Join(BaseArguments, decoder, $"-i \"{input}\"", Join(encoder), $"\"{output}\"")) };
        }

        private static string Join(params string[] arguments) => string.Join(" ", arguments.Where(argument => !string.IsNullOrEmpty(argument)));

        private static string JoinFilters(params string[] filters) => string.Join(",", filters.Where(filter => !string.IsNullOrEmpty(filter)));

        private static string Audio(ConversionPreset preset, Func<string> encoder) => preset.GetSettingsValue<bool>(Keys.EnableAudio) ? encoder() : "-an";

        /// https://trac.ffmpeg.org/wiki/AudioChannelManipulation
        private static string Channels(ConversionPreset preset)
        {
            int count = preset.GetSettingsValue<int>(Keys.AudioChannelCount);
            return count > 0 ? $"-ac {count}" : null;
        }

        private static string Filter(ConversionPreset preset, HardwareAccelerationMode hardwareAcceleration = HardwareAccelerationMode.Off)
        {
            string filters = TransformFilters(preset, hardwareAcceleration);
            return string.IsNullOrEmpty(filters) ? null : $"-vf \"{filters}\"";
        }

        private static string TransformFilters(ConversionPreset preset, HardwareAccelerationMode hardwareAcceleration)
        {
            float scaleFactor = preset.GetSettingsValue<float>(Keys.VideoScale);
            string factor = scaleFactor.ToString("#.##", CultureInfo.InvariantCulture);
            string rotation = Rotation(preset.GetSettingsValue<float>(Keys.VideoRotation));

            if (preset.OutputType != OutputType.Mkv && preset.OutputType != OutputType.Mp4)
            {
                return JoinFilters(Math.Abs(scaleFactor - 1f) >= 0.005f ? $"scale=iw*{factor}:ih*{factor}" : null, rotation);
            }

            // The size of the H.264 videos needs to be divisible by 2. Force yuv420p for broad player compatibility:
            // http://trac.ffmpeg.org/wiki/Encode/H.264#Encodingfordumbplayers
            if (hardwareAcceleration == HardwareAccelerationMode.CUDA)
            {
                return JoinFilters($"scale_cuda=trunc(iw*{factor}/2)*2:trunc(ih*{factor}/2)*2:format=yuv420p", rotation);
            }

            return JoinFilters($"scale=trunc(iw*{factor}/2)*2:trunc(ih*{factor}/2)*2", rotation, "format=yuv420p");
        }

        /// <summary>
        /// Get the filter of a counterclockwise rotation.
        /// </summary>
        private static string Rotation(float angle)
        {
            switch ((int)Math.Round(angle))
            {
                case 0:
                    return null;

                case 90:
                    return "transpose=2";

                case 180:
                    return "vflip,hflip";

                case 270:
                    return "transpose=1";

                default:
                    Debug.LogError($"Unsupported rotation: {angle}°");
                    return null;
            }
        }

        private static string H264(HardwareAccelerationMode hardwareAcceleration, VideoEncodingSpeed speed, int quality)
        {
            // The range of the quantizer scale is 0-51: where 0 is lossless, 23 is default, and 51 is worst possible.
            int quantizer = 51 - quality;
            switch (hardwareAcceleration)
            {
                case HardwareAccelerationMode.CUDA:
                    return $"-c:v h264_nvenc -preset {NvencPreset(speed)} -rc constqp -qp {quantizer}";

                case HardwareAccelerationMode.AMF:
                    return $"-c:v h264_amf -usage transcoding -quality {AmfQuality(speed)} -qp_i {quantizer} -qp_p {quantizer} -qp_b {Math.Min(51, quantizer + 2)}";

                case HardwareAccelerationMode.QSV:
                    // https://trac.ffmpeg.org/wiki/Hardware/QuickSync - 0 would mean that the quality is not set.
                    return $"-c:v h264_qsv -preset {QsvPreset(speed)} -global_quality {Math.Max(1, quantizer)}";

                default:
                    return $"-c:v libx264 -preset {speed.ToString().ToLowerInvariant()} -crf {quantizer}";
            }
        }

        private static string NvencPreset(VideoEncodingSpeed speed)
        {
            switch (speed)
            {
                case VideoEncodingSpeed.UltraFast:
                    return "p1";

                case VideoEncodingSpeed.SuperFast:
                    return "p2";

                case VideoEncodingSpeed.VeryFast:
                    return "p3";

                case VideoEncodingSpeed.Slow:
                    return "p5";

                case VideoEncodingSpeed.Slower:
                    return "p6";

                case VideoEncodingSpeed.VerySlow:
                    return "p7";

                default:
                    return "p4";
            }
        }

        private static string AmfQuality(VideoEncodingSpeed speed)
        {
            switch (speed)
            {
                case VideoEncodingSpeed.Medium:
                case VideoEncodingSpeed.Slow:
                    return "balanced";

                case VideoEncodingSpeed.Slower:
                case VideoEncodingSpeed.VerySlow:
                    return "quality";

                default:
                    return "speed";
            }
        }

        private static string QsvPreset(VideoEncodingSpeed speed)
        {
            // There is nothing faster than veryfast.
            bool isFastest = speed == VideoEncodingSpeed.UltraFast || speed == VideoEncodingSpeed.SuperFast;
            return (isFastest ? VideoEncodingSpeed.VeryFast : speed).ToString().ToLowerInvariant();
        }

        private static string WavCodec(EncodingMode encoding)
        {
            // https://trac.ffmpeg.org/wiki/audio%20types
            return encoding switch
            {
                EncodingMode.Wav8 => "pcm_u8", // 8-bit wav samples are always unsigned.
                EncodingMode.Wav16 => "pcm_s16le",
                EncodingMode.Wav24 => "pcm_s24le",
                EncodingMode.Wav32 => "pcm_s32le",
                _ => throw new ArgumentOutOfRangeException(nameof(encoding), encoding, "Unknown Wav encoding."),
            };
        }

        /// https://trac.ffmpeg.org/wiki/Encode/MP3
        private static int Mp3Quality(int bitrate) => bitrate switch
        {
            245 => 0,
            225 => 1,
            190 => 2,
            175 => 3,
            165 => 4,
            130 => 5,
            115 => 6,
            100 => 7,
            85 => 8,
            65 => 9,
            _ => throw new ArgumentOutOfRangeException(nameof(bitrate), bitrate, "Unknown mp3 bitrate."),
        };

        /// http://wiki.hydrogenaud.io/index.php?title=Recommended_Ogg_Vorbis
        private static int VorbisQuality(int bitrate) => bitrate switch
        {
            500 => 10,
            320 => 9,
            256 => 8,
            224 => 7,
            192 => 6,
            160 => 5,
            128 => 4,
            112 => 3,
            96 => 2,
            80 => 1,
            64 => 0,
            48 => -1,
            32 => -2,
            _ => throw new ArgumentOutOfRangeException(nameof(bitrate), bitrate, "Unknown Ogg bitrate."),
        };

        /// See the file Resources/FFMPEG retro engineering.ods for details.
        private static string AacQuality(int bitrate) => bitrate switch
        {
            460 => "3.9",
            340 => "3",
            256 => "2.2",
            224 => "1.9",
            192 => "1.6",
            155 => "1.3",
            128 => "1",
            112 => "0.9",
            96 => "0.75",
            80 => "0.6",
            64 => "0.45",
            48 => "0.3",
            32 => "0.2",
            16 => "0.1",
            _ => throw new ArgumentOutOfRangeException(nameof(bitrate), bitrate, "Unknown AAC bitrate."),
        };
    }
}
