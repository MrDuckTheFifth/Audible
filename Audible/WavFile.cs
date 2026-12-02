using System;
using System.IO;
using System.Text;

namespace Audible {
    // Decoded audio held in memory as 16-bit samples, interleaved when stereo.
    public sealed class AudioClipData {
        public readonly string Path;
        public readonly short[] Samples;
        public readonly int Channels;
        public readonly int SampleRate;

        public AudioClipData(string path, short[] samples, int channels, int sampleRate) {
            Path = path;
            Samples = samples;
            Channels = channels;
            SampleRate = sampleRate;
        }

        public int Frames => Samples.Length / Channels;
        public double Seconds => (double)Frames / SampleRate;
    }

    // Reads PCM (8/16/24/32-bit) and float WAV files. Anything above two channels keeps the first two.
    public static class WavFile {
        private const int MaxSeconds = 15 * 60;

        public static AudioClipData Load(string path) {
            using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))

            using (BinaryReader reader = new BinaryReader(stream)) {

                if (ReadTag(reader) != "RIFF")
                    throw new InvalidDataException("not a WAV file (no RIFF header)");

                reader.ReadUInt32();

                if (ReadTag(reader) != "WAVE")
                    throw new InvalidDataException("not a WAV file (no WAVE tag)");

                int format = 0, channels = 0, sampleRate = 0, blockAlign = 0, bits = 0;

                while (stream.Position + 8 <= stream.Length) {
                    string tag = ReadTag(reader);
                    long size = reader.ReadUInt32();
                    long start = stream.Position;

                    if (tag == "fmt ") {
                        format = reader.ReadUInt16();
                        channels = reader.ReadUInt16();
                        sampleRate = reader.ReadInt32();
                        reader.ReadInt32();
                        blockAlign = reader.ReadUInt16();
                        bits = reader.ReadUInt16();

                        // WAVE_FORMAT_EXTENSIBLE: the real format is the first two bytes of the sub-format GUID.
                        if (format == 0xFFFE && size >= 40) {
                            reader.ReadUInt16();
                            reader.ReadUInt16();
                            reader.ReadUInt32();
                            format = reader.ReadUInt16();
                        }
                    }
                    else if (tag == "data") {
                        if (channels == 0)
                            throw new InvalidDataException("data chunk before fmt chunk");

                        // Some tools write 0 or 0xFFFFFFFF here when they stream; use what is left of the file.
                        long available = stream.Length - start;
                        if (size == 0 || size > available)
                            size = available;

                        return ReadSamples(reader, path, size, format, channels, sampleRate, blockAlign, bits);
                    }

                    stream.Position = start + size + (size & 1);
                }

                throw new InvalidDataException("no data chunk");
            }
        }

        private static AudioClipData ReadSamples(BinaryReader reader, string path, long size, int format, int channels, int sampleRate, int blockAlign, int bits) {
            bool pcm = format == 1 && (bits == 8 || bits == 16 || bits == 24 || bits == 32);
            bool ieeeFloat = format == 3 && (bits == 32 || bits == 64);
            if (!pcm && !ieeeFloat)
                throw new InvalidDataException($"unsupported WAV encoding (format {format}, {bits}-bit), save it as 16-bit PCM");
            if (channels < 1 || sampleRate < 8000 || sampleRate > 192000)
                throw new InvalidDataException($"unsupported WAV layout ({channels} ch, {sampleRate} Hz)");

            int bytesPerSample = bits / 8;
            if (blockAlign < channels * bytesPerSample)
                blockAlign = channels * bytesPerSample;

            long frames = size / blockAlign;
            if (frames == 0)
                throw new InvalidDataException("the file has no audio in it");
            if (frames > (long)MaxSeconds * sampleRate)
                throw new InvalidDataException($"longer than {MaxSeconds / 60} minutes, trim it down");

            int outChannels = channels >= 2 ? 2 : 1;
            short[] samples = new short[frames * outChannels];

            byte[] buffer = new byte[blockAlign * 4096];
            long frame = 0;
            while (frame < frames) {
                int want = (int)Math.Min(4096, frames - frame);
                int got = ReadFully(reader, buffer, want * blockAlign) / blockAlign;
                if (got == 0)
                    break;

                for (int i = 0; i < got; i++) {
                    int offset = i * blockAlign;
                    long o = (frame + i) * outChannels;
                    for (int c = 0; c < outChannels; c++)
                        samples[o + c] = ReadSample(buffer, offset + c * bytesPerSample, bits, ieeeFloat);
                }

                frame += got;
            }

            if (frame < frames)
                Array.Resize(ref samples, (int)(frame * outChannels));
            if (samples.Length == 0)
                throw new InvalidDataException("the file has no audio in it");

            return new AudioClipData(path, samples, outChannels, sampleRate);
        }

        private static short ReadSample(byte[] b, int i, int bits, bool ieeeFloat) {
            if (ieeeFloat) {
                double value = bits == 32 ? BitConverter.ToSingle(b, i) : BitConverter.ToDouble(b, i);
                if (value > 1.0) value = 1.0;
                if (value < -1.0) value = -1.0;
                return (short)(value * 32767.0);
            }

            switch (bits) {
                case 8: return (short)((b[i] - 128) << 8);
                case 16: return (short)(b[i] | (b[i + 1] << 8));
                case 24: return (short)(b[i + 1] | (b[i + 2] << 8));
                default: return (short)(b[i + 2] | (b[i + 3] << 8));
            }
        }

        private static int ReadFully(BinaryReader reader, byte[] buffer, int count) {
            int read = 0;
            while (read < count) {
                int n = reader.Read(buffer, read, count - read);
                if (n == 0)
                    break;
                read += n;
            }
            return read;
        }

        private static string ReadTag(BinaryReader reader) {
            return Encoding.ASCII.GetString(reader.ReadBytes(4));
        }
    }
}