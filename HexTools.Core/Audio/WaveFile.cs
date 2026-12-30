using System;
using System.IO;
using System.Text;

namespace HexTools.Core.Audio
{
    /// <summary>Reads and writes .wav files.</summary>
    public static class WaveFile
    {
        /// <summary>Length of the part with one loop.</summary>
        private const int SamplerLength = 60;
        private const int Pcm = 1, Float = 3, Extensible = 0xFFFE;

        public static void Write(Stream stream, AudioClip clip)
        {
            var channels = clip.Channels.Length;
            var size = clip.Length * channels * 2;
            var writer = new BinaryWriter(stream, Encoding.ASCII);
            writer.Write(Encoding.ASCII.GetBytes("RIFF"));
            writer.Write(36 + size + (clip.LoopStart < 0 ? 0 : 8 + SamplerLength));
            writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
            writer.Write(16);
            writer.Write((short)Pcm);
            writer.Write((short)channels);
            writer.Write(clip.SampleRate);
            writer.Write(clip.SampleRate * channels * 2);
            writer.Write((short)(channels * 2));
            writer.Write((short)16);
            writer.Write(Encoding.ASCII.GetBytes("data"));
            writer.Write(size);
            for (var i = 0; i < clip.Length; i++)
                foreach (var channel in clip.Channels)
                    writer.Write((short)Math.Round(Math.Max(-32768, Math.Min(32767, channel[i] * 32768.0))));
            if (clip.LoopStart >= 0) WriteLoop(writer, clip);
            writer.Flush();
        }

        /// <summary>The place where it is repeated, in the way which audio programs know.</summary>
        private static void WriteLoop(BinaryWriter writer, AudioClip clip)
        {
            const int middleC = 60;
            writer.Write(Encoding.ASCII.GetBytes("smpl"));
            writer.Write(SamplerLength);
            foreach (int value in new[] { 0, 0, (int)(1000000000L / clip.SampleRate), middleC, 0, 0, 0, 1, 0 }) writer.Write(value);
            foreach (int value in new[] { 0, 0, clip.LoopStart, clip.Length - 1, 0, 0 }) writer.Write(value);
        }

        /// <summary>Reads 8, 16, 24 and 32 bit files, whole numbers or floating point.</summary>
        public static AudioClip Read(Stream stream)
        {
            byte[] data;
            using (var memory = new MemoryStream())
            {
                stream.CopyTo(memory);
                data = memory.ToArray();
            }
            if (data.Length < 12 || Name(data, 0) != "RIFF" || Name(data, 8) != "WAVE") throw new InvalidDataException("This is not a .wav file.");
            int kind = 0, channels = 0, rate = 0, bits = 0;
            AudioClip clip = null;
            var loopStart = -1;
            for (long at = 12; at + 8 <= data.Length;)
            {
                var name = Name(data, (int)at);
                var length = BitConverter.ToUInt32(data, (int)at + 4);
                at += 8;
                if (name == "fmt " && length >= 16 && at + 16 <= data.Length)
                {
                    kind = BitConverter.ToUInt16(data, (int)at);
                    channels = BitConverter.ToUInt16(data, (int)at + 2);
                    rate = BitConverter.ToInt32(data, (int)at + 4);
                    bits = BitConverter.ToUInt16(data, (int)at + 14);
                    if (kind == Extensible && length >= 26 && at + 26 <= data.Length) kind = BitConverter.ToUInt16(data, (int)at + 24);
                }
                else if (name == "data")
                {
                    if (channels == 0 || rate <= 0) throw new InvalidDataException("This .wav file has no format description.");
                    clip = Samples(data, (int)at, (int)Math.Min(length, data.Length - at), kind, channels, rate, bits);
                }
                else if (name == "smpl" && length >= SamplerLength && at + SamplerLength <= data.Length && BitConverter.ToInt32(data, (int)at + 28) > 0)
                    loopStart = BitConverter.ToInt32(data, (int)at + 44);
                at += length + (length & 1);
            }
            if (clip == null) throw new InvalidDataException("This .wav file has no sound in it.");
            if (loopStart >= 0 && loopStart < clip.Length) clip.LoopStart = loopStart;
            return clip;
        }

        private static AudioClip Samples(byte[] data, int at, int length, int kind, int channelCount, int rate, int bits)
        {
            var width = bits / 8;
            if (!(kind == Pcm && (bits == 8 || bits == 16 || bits == 24 || bits == 32) || kind == Float && (bits == 32 || bits == 64)))
                throw new InvalidDataException($"This .wav file is compressed (format {kind}, {bits} bits). Save it as PCM and try again.");
            var channels = new float[channelCount][];
            var count = length / (width * channelCount);
            for (var c = 0; c < channelCount; c++) channels[c] = new float[count];
            for (var i = 0; i < count; i++)
                for (var c = 0; c < channelCount; c++, at += width)
                {
                    double value;
                    if (kind == Float) value = bits == 32 ? BitConverter.ToSingle(data, at) : BitConverter.ToDouble(data, at);
                    else if (bits == 8) value = (data[at] - 128) / 128.0;
                    else if (bits == 16) value = BitConverter.ToInt16(data, at) / 32768.0;
                    else if (bits == 24) value = ((sbyte)data[at + 2] << 16 | data[at + 1] << 8 | data[at]) / 8388608.0;
                    else value = BitConverter.ToInt32(data, at) / 2147483648.0;
                    channels[c][i] = double.IsNaN(value) ? 0 : (float)value;
                }
            return new AudioClip(rate, channels);
        }

        private static string Name(byte[] data, int at) => Encoding.ASCII.GetString(data, at, 4);
    }
}
