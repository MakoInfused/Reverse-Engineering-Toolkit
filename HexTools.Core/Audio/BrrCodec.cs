using System;

namespace HexTools.Core.Audio
{
    /// <summary>The sample format of the SNES: blocks of 9 bytes for 16 samples, each with a shift and one of four filters.</summary>
    public static class BrrCodec
    {
        public const int BlockSize = 9;
        public const int BlockSamples = 16;

        /// <summary>One sample. <paramref name="old"/> is the sample before, <paramref name="older"/> half of the one before that.</summary>
        internal static int Decode(int header, int nibble, int old, int older)
        {
            var shift = header >> 4;
            var s = shift > 12 ? (nibble < 0 ? -2048 : 0) : (nibble << shift) >> 1;
            switch (header >> 2 & 3)
            {
                case 1: s += old >> 1; s += -old >> 5; break;
                case 2: s += old - older; s += older >> 4; s += old * -3 >> 6; break;
                case 3: s += old - older; s += old * -13 >> 7; s += older * 3 >> 4; break;
            }
            return (short)((s < -32768 ? -32768 : s > 32767 ? 32767 : s) * 2);
        }

        /// <summary>Turns blocks into samples. Stops after the block which is marked as the last one.</summary>
        public static float[] Decode(byte[] data, int offset, int blocks)
        {
            var result = new float[blocks * BlockSamples];
            int old = 0, before = 0, count = 0;
            for (var b = 0; b < blocks && offset + BlockSize <= data.Length; b++, offset += BlockSize)
            {
                for (var i = 0; i < BlockSamples; i++)
                {
                    var pair = data[offset + 1 + i / 2];
                    var nibble = (sbyte)(i % 2 == 0 ? pair & 0xF0 : pair << 4) >> 4;
                    var s = Decode(data[offset], nibble, old, before >> 1);
                    before = old;
                    old = s;
                    result[count++] = s / 32768f;
                }
                if ((data[offset] & 1) != 0) break;
            }
            Array.Resize(ref result, count);
            return result;
        }

        /// <summary>
        /// Turns samples into blocks. The number of samples is filled up to whole blocks.
        /// </summary>
        /// <param name="independent">A block which must not depend on the blocks before it, because a loop continues there; -1 for none.</param>
        /// <param name="last">Marks the last block as the end of the sample.</param>
        public static byte[] Encode(float[] samples, int independent = -1, bool last = false)
        {
            var blocks = (samples.Length + BlockSamples - 1) / BlockSamples;
            var result = new byte[blocks * BlockSize];
            var target = new int[BlockSamples];
            var nibbles = new int[BlockSamples];
            var best = new int[BlockSamples];
            int old = 0, before = 0;
            for (var b = 0; b < blocks; b++)
            {
                for (var i = 0; i < BlockSamples; i++)
                {
                    var at = b * BlockSamples + i;
                    // The chip wraps around above this level when it mixes neighbouring samples.
                    target[i] = at < samples.Length ? (int)Math.Round(Math.Max(-1f, Math.Min(1f, samples[at])) * 30000) : 0;
                }
                var bestError = double.MaxValue;
                int bestHeader = 0, bestOld = 0, bestBefore = 0;
                var filters = b == 0 || b == independent ? 1 : 4;
                for (var filter = 0; filter < filters; filter++)
                    for (var shift = 0; shift <= 12; shift++)
                    {
                        var header = shift << 4 | filter << 2;
                        double error = 0;
                        int o = old, p = before;
                        for (var i = 0; i < BlockSamples && error < bestError; i++)
                        {
                            var predicted = Decode(header & 0x0C, 0, o, p >> 1);
                            var wanted = (target[i] - predicted) / 2.0;
                            var nibble = (int)Math.Round(wanted * 2 / (1 << shift));
                            nibble = nibble < -8 ? -8 : nibble > 7 ? 7 : nibble;
                            var s = Decode(header, nibble, o, p >> 1);
                            double difference = s - target[i];
                            error += difference * difference;
                            nibbles[i] = nibble;
                            p = o;
                            o = s;
                        }
                        if (error >= bestError) continue;
                        bestError = error;
                        bestHeader = header;
                        bestOld = o;
                        bestBefore = p;
                        Array.Copy(nibbles, best, BlockSamples);
                    }
                old = bestOld;
                before = bestBefore;
                var offset = b * BlockSize;
                result[offset] = (byte)(bestHeader | (last && b == blocks - 1 ? 1 : 0));
                for (var i = 0; i < 8; i++) result[offset + 1 + i] = (byte)((best[i * 2] & 15) << 4 | best[i * 2 + 1] & 15);
            }
            return result;
        }
    }
}
