using System;
using System.IO;
using NVorbis;
using OggVorbisEncoder;

namespace HexTools.Core.Audio
{
    /// <summary>Reads and writes .ogg files with Vorbis sound.</summary>
    public static class OggFile
    {
        private const int BlockLength = 1024;

        /// <summary>The encoder drops this much of the start.</summary>
        private const int Lead = 1024;

        /// <summary>The encoder is reliable with two channels, at these rates and up to this quality only.</summary>
        private const int LowestRate = 32000, HighestRate = 48000;
        private const float Quality = 0.5f;

        public static AudioClip Read(Stream stream)
        {
            try
            {
                using (var reader = new VorbisReader(stream, false))
                {
                    var channels = reader.Channels;
                    var buffer = new float[channels * 4096];
                    var samples = new float[channels][];
                    var length = 0;
                    for (var c = 0; c < channels; c++) samples[c] = new float[65536];
                    int read;
                    while ((read = reader.ReadSamples(buffer, 0, buffer.Length)) > 0)
                    {
                        var count = read / channels;
                        for (var c = 0; c < channels; c++)
                        {
                            if (length + count > samples[c].Length) Array.Resize(ref samples[c], Math.Max(samples[c].Length * 2, length + count));
                            for (var i = 0; i < count; i++) samples[c][length + i] = buffer[i * channels + c];
                        }
                        length += count;
                    }
                    for (var c = 0; c < channels; c++) Array.Resize(ref samples[c], length);
                    return new AudioClip(reader.SampleRate, samples);
                }
            }
            catch (ArgumentException error)
            {
                throw new InvalidDataException("This .ogg file has no Vorbis sound in it.", error);
            }
        }

        /// <summary>Writes the clip with two channels. A clip with a low sample rate gets a higher one.</summary>
        public static void Write(Stream stream, AudioClip clip)
        {
            clip = Prepare(clip);
            var info = VorbisInfo.InitVariableBitRate(clip.Channels.Length, clip.SampleRate, Quality);
            var ogg = new OggStream(Environment.TickCount);
            ogg.PacketIn(HeaderPacketBuilder.BuildInfoPacket(info));
            ogg.PacketIn(HeaderPacketBuilder.BuildCommentsPacket(new Comments()));
            ogg.PacketIn(HeaderPacketBuilder.BuildBooksPacket(info));
            Flush(ogg, stream, true);

            var state = ProcessingState.Create(info);
            for (var at = 0; at < clip.Length; at += BlockLength)
            {
                state.WriteData(clip.Channels, Math.Min(BlockLength, clip.Length - at), at);
                WritePackets(state, ogg, stream);
            }
            state.WriteEndOfStream();
            WritePackets(state, ogg, stream);
            Flush(ogg, stream, true);
        }

        private static AudioClip Prepare(AudioClip clip)
        {
            clip = clip.Resample(Math.Max(LowestRate, Math.Min(HighestRate, clip.SampleRate)));
            var channels = new float[2][];
            for (var c = 0; c < 2; c++)
            {
                // The end is filled up as well, so nothing of it is lost.
                channels[c] = new float[(Lead + clip.Length + Lead) / BlockLength * BlockLength + BlockLength];
                Array.Copy(clip.Channels[Math.Min(c, clip.Channels.Length - 1)], 0, channels[c], Lead, clip.Length);
            }
            return new AudioClip(clip.SampleRate, channels);
        }

        private static void WritePackets(ProcessingState state, OggStream ogg, Stream stream)
        {
            while (!ogg.Finished && state.PacketOut(out var packet))
            {
                ogg.PacketIn(packet);
                Flush(ogg, stream, false);
            }
        }

        private static void Flush(OggStream ogg, Stream stream, bool all)
        {
            while (ogg.PageOut(out var page, all))
            {
                stream.Write(page.Header, 0, page.Header.Length);
                stream.Write(page.Body, 0, page.Body.Length);
            }
        }
    }
}
