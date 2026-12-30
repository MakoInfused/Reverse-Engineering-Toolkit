using System;

namespace HexTools.Core.Audio
{
    /// <summary>A piece of sound: samples from -1 to 1 for one or more channels.</summary>
    public sealed class AudioClip
    {
        public AudioClip(int sampleRate, params float[][] channels)
        {
            if (sampleRate < 1) throw new ArgumentOutOfRangeException(nameof(sampleRate));
            if (channels == null || channels.Length == 0) throw new ArgumentException("A clip needs at least one channel.", nameof(channels));
            SampleRate = sampleRate;
            Channels = channels;
        }

        public int SampleRate { get; }
        public float[][] Channels { get; }

        /// <summary>The sample where it goes on after the end, or -1 when it is played once.</summary>
        public int LoopStart { get; set; } = -1;

        /// <summary>The number of samples in each channel.</summary>
        public int Length => Channels[0].Length;

        public TimeSpan Duration => TimeSpan.FromSeconds(Length / (double)SampleRate);

        /// <summary>The highest level in any channel.</summary>
        public float Peak
        {
            get
            {
                var peak = 0f;
                foreach (var channel in Channels)
                    foreach (var sample in channel) peak = Math.Max(peak, Math.Abs(sample));
                return peak;
            }
        }

        /// <summary>The average of all channels.</summary>
        public AudioClip ToMono()
        {
            if (Channels.Length == 1) return this;
            var mono = new float[Length];
            foreach (var channel in Channels)
                for (var i = 0; i < mono.Length; i++) mono[i] += channel[i] / Channels.Length;
            return new AudioClip(SampleRate, mono) { LoopStart = LoopStart };
        }

        /// <summary>A part of the clip.</summary>
        public AudioClip Cut(int start, int length)
        {
            start = Math.Max(0, Math.Min(start, Length));
            length = Math.Max(0, Math.Min(length, Length - start));
            var channels = new float[Channels.Length][];
            for (var c = 0; c < channels.Length; c++)
            {
                channels[c] = new float[length];
                Array.Copy(Channels[c], start, channels[c], 0, length);
            }
            return new AudioClip(SampleRate, channels);
        }

        /// <summary>Changes the volume.</summary>
        public AudioClip Scale(float factor)
        {
            var channels = new float[Channels.Length][];
            for (var c = 0; c < channels.Length; c++) channels[c] = Array.ConvertAll(Channels[c], s => s * factor);
            return new AudioClip(SampleRate, channels) { LoopStart = LoopStart };
        }

        /// <summary>Bends everything above a limit, so that nothing goes over 1. That is much less audible than cutting it off.</summary>
        public void Round(float limit = 0.7f)
        {
            foreach (var channel in Channels)
                for (var i = 0; i < channel.Length; i++)
                {
                    var level = Math.Abs(channel[i]);
                    if (level <= limit) continue;
                    var over = (level - limit) / (1 - limit);
                    channel[i] = Math.Sign(channel[i]) * (limit + (1 - limit) * over / (1 + over));
                }
        }

        /// <summary>Fades the last part out, so it does not end abruptly.</summary>
        public void FadeOut(double seconds)
        {
            var count = (int)Math.Min(Length, seconds * SampleRate);
            foreach (var channel in Channels)
                for (var i = 0; i < count; i++) channel[Length - 1 - i] *= i / (float)count;
        }

        /// <summary>Converts to another sample rate.</summary>
        public AudioClip Resample(int sampleRate) =>
            sampleRate == SampleRate ? this : Resample(sampleRate, (int)Math.Round(Length * (double)sampleRate / SampleRate));

        /// <summary>
        /// Converts to another sample rate with an exact number of samples; a slightly different number plays unnoticeably faster or slower.
        /// Frequencies which the new rate cannot hold are filtered out.
        /// </summary>
        public AudioClip Resample(int sampleRate, int length)
        {
            const int Zeros = 16, Steps = 512;
            var step = length == 0 ? 1 : Length / (double)length;
            var cutoff = Math.Min(1, 1 / step) * 0.96;
            var reach = Zeros / cutoff;
            var window = new double[Zeros * Steps + 2];
            for (var i = 0; i < window.Length - 1; i++)
            {
                var x = i / (double)Steps;
                var sinc = i == 0 ? 1 : Math.Sin(Math.PI * x) / (Math.PI * x);
                window[i] = x >= Zeros ? 0 : sinc * (0.42 + 0.5 * Math.Cos(Math.PI * x / Zeros) + 0.08 * Math.Cos(2 * Math.PI * x / Zeros));
            }
            var channels = new float[Channels.Length][];
            for (var c = 0; c < channels.Length; c++)
            {
                var source = Channels[c];
                var target = new float[length];
                for (var i = 0; i < length; i++)
                {
                    var center = i * step;
                    double sum = 0;
                    var end = Math.Min(source.Length - 1, (int)Math.Floor(center + reach));
                    for (var k = Math.Max(0, (int)Math.Ceiling(center - reach)); k <= end; k++)
                    {
                        var x = Math.Abs(k - center) * cutoff * Steps;
                        var at = (int)x;
                        if (at >= Zeros * Steps) continue;
                        sum += source[k] * (window[at] + (window[at + 1] - window[at]) * (x - at));
                    }
                    target[i] = (float)(sum * cutoff);
                }
                channels[c] = target;
            }
            return new AudioClip(sampleRate, channels) { LoopStart = LoopStart < 0 ? -1 : (int)Math.Round(LoopStart / step) };
        }

        /// <summary>
        /// Raises the high frequencies which the SNES loses when it plays a sample, so the result sounds like the source.
        /// The highest ones are raised only a little, to keep noise low.
        /// </summary>
        public AudioClip Sharpen(int passes = 3)
        {
            var channels = new float[Channels.Length][];
            for (var c = 0; c < channels.Length; c++)
            {
                var source = Channels[c];
                var current = (float[])source.Clone();
                for (var pass = 0; pass < passes; pass++)
                {
                    var next = new float[current.Length];
                    for (var i = 0; i < current.Length; i++)
                    {
                        var before = i == 0 ? current[i] : current[i - 1];
                        var after = i == current.Length - 1 ? current[i] : current[i + 1];
                        next[i] = current[i] + source[i] - (before + after) * 0.1819f - current[i] * 0.6362f;
                    }
                    current = next;
                }
                channels[c] = current;
            }
            return new AudioClip(SampleRate, channels) { LoopStart = LoopStart };
        }
    }
}
