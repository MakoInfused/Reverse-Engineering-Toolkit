using System;

namespace HexTools.Core.Audio
{
    /// <summary>The chip which mixes the eight voices of the SNES: samples in BRR format, envelopes, noise and echo at 32000 Hz.</summary>
    public sealed class SnesDsp
    {
        /// <summary>The samples per second which the chip produces.</summary>
        public const int SampleRate = 32000;

        private static readonly int[] Gauss = CreateGauss();
        private static readonly int[] RateLength =
        {
            0, 2048, 1536, 1280, 1024, 768, 640, 512, 384, 320, 256, 192, 160, 128, 96, 80,
            64, 48, 40, 32, 24, 20, 16, 12, 10, 8, 6, 5, 4, 3, 2, 1
        };
        private static readonly int[] RateOffset =
        {
            0, 0, 1040, 536, 0, 1040, 536, 0, 1040, 536, 0, 1040, 536, 0, 1040, 536,
            0, 1040, 536, 0, 1040, 536, 0, 1040, 536, 0, 1040, 536, 0, 1040, 0, 0
        };

        private readonly byte[] _memory;
        private readonly byte[] _registers = new byte[128];
        private readonly Voice[] _voices = new Voice[8];
        private readonly int[,] _echo = new int[2, 8];
        private int _counter, _echoIndex, _echoOffset, _echoLength, _noise = -0x4000, _keyOn, _ended;
        private bool _odd;

        private enum Stage { Attack, Decay, Sustain, Release }

        private sealed class Voice
        {
            public readonly int[] Samples = new int[12];
            public int Position, Fraction, Address, Offset, Delay, Envelope, Hidden, Output;
            public Stage Stage = Stage.Release;
        }

        public SnesDsp(byte[] memory)
        {
            _memory = memory;
            for (var i = 0; i < 8; i++) _voices[i] = new Voice();
            _registers[0x6C] = 0xE0;
        }

        /// <summary>Voices which are not mixed, one bit each.</summary>
        public int Muted { get; set; }

        public int Read(int register) => register == 0x7C ? _ended : _registers[register];

        public void Write(int register, int value)
        {
            _registers[register] = (byte)value;
            if (register == 0x4C) _keyOn = value;
            else if (register == 0x7C) _ended = 0;
        }

        /// <summary>Level of the loudest envelope, 0 when every voice is silent.</summary>
        public int Loudest
        {
            get
            {
                var level = 0;
                foreach (var voice in _voices) level = Math.Max(level, voice.Envelope);
                return level;
            }
        }

        private static int[] CreateGauss()
        {
            var raw = new double[512];
            for (var n = 0; n < 512; n++)
            {
                var k = 0.5 + n;
                var s = Math.Sin(Math.PI * k * 1.280 / 1024);
                var t = (Math.Cos(Math.PI * k * 2.000 / 1023) - 1) * 0.50;
                var u = (Math.Cos(Math.PI * k * 4.000 / 1023) - 1) * 0.08;
                raw[511 - n] = s * (t + u + 1.0) / k;
            }
            var table = new int[512];
            for (var phase = 0; phase < 128; phase++)
            {
                var scale = 2048.0 / (raw[phase] + raw[phase + 256] + raw[511 - phase] + raw[255 - phase]);
                table[phase] = (int)(raw[phase] * scale + 0.5);
                table[phase + 256] = (int)(raw[phase + 256] * scale + 0.5);
                table[511 - phase] = (int)(raw[511 - phase] * scale + 0.5);
                table[255 - phase] = (int)(raw[255 - phase] * scale + 0.5);
            }
            return table;
        }

        private bool Due(int rate) => rate != 0 && (_counter + RateOffset[rate]) % RateLength[rate] == 0;
        private static int Clamp(int value) => value < -32768 ? -32768 : value > 32767 ? 32767 : value;
        private int Word(int address) => _memory[address & 0xFFFF] | _memory[(address + 1) & 0xFFFF] << 8;

        public void NextSample(out short left, out short right)
        {
            _odd = !_odd;
            _counter = _counter == 0 ? 0x77FF : _counter - 1;
            var keyOn = 0;
            if (_odd) { keyOn = _keyOn; _keyOn = 0; }
            var keyOff = _registers[0x5C];
            var reset = (_registers[0x6C] & 0x80) != 0;

            if (Due(_registers[0x6C] & 31))
            {
                var feedback = (_noise << 13) ^ (_noise << 14);
                _noise = (feedback & 0x4000) ^ ((_noise & 0x7FFF) >> 1);
            }

            int mainLeft = 0, mainRight = 0, echoLeft = 0, echoRight = 0, before = 0;
            for (var i = 0; i < 8; i++)
            {
                var voice = _voices[i];
                var bit = 1 << i;
                var at = i << 4;
                var pitch = (_registers[at + 2] | _registers[at + 3] << 8) & 0x3FFF;
                if (i > 0 && (_registers[0x2D] & bit) != 0) pitch += ((before >> 5) * pitch) >> 10;

                var entry = (_registers[0x5D] << 8) + _registers[at + 4] * 4;
                var header = _memory[voice.Address & 0xFFFF];
                if (voice.Delay > 0)
                {
                    if (voice.Delay == 5)
                    {
                        voice.Address = Word(entry);
                        voice.Offset = 1;
                        voice.Position = 0;
                        header = 0;
                        _ended &= ~bit;
                    }
                    voice.Envelope = 0;
                    voice.Hidden = 0;
                    voice.Delay--;
                    voice.Fraction = (voice.Delay & 3) != 0 ? 0x4000 : 0;
                    pitch = 0;
                }

                var output = Interpolate(voice);
                if ((_registers[0x3D] & bit) != 0) output = (short)(_noise << 1);
                output = ((output * voice.Envelope) >> 11) & ~1;
                voice.Output = before = output;
                _registers[at + 8] = (byte)(voice.Envelope >> 4);
                _registers[at + 9] = (byte)(output >> 8);

                if (reset || (header & 3) == 1) { voice.Stage = Stage.Release; voice.Envelope = 0; }
                if (_odd)
                {
                    if ((keyOff & bit) != 0) voice.Stage = Stage.Release;
                    if ((keyOn & bit) != 0) { voice.Delay = 5; voice.Stage = Stage.Attack; }
                }
                if (voice.Delay == 0) RunEnvelope(voice, at);

                if (voice.Fraction >= 0x4000)
                {
                    Decode(voice, _memory[voice.Address & 0xFFFF]);
                    voice.Offset += 2;
                    if (voice.Offset >= 9)
                    {
                        if ((_memory[voice.Address & 0xFFFF] & 1) != 0)
                        {
                            voice.Address = Word(entry + 2);
                            if (voice.Delay == 0) _ended |= bit;
                        }
                        else voice.Address = (voice.Address + 9) & 0xFFFF;
                        voice.Offset = 1;
                    }
                }
                voice.Fraction = (voice.Fraction & 0x3FFF) + pitch;
                if (voice.Fraction > 0x7FFF) voice.Fraction = 0x7FFF;

                if ((Muted & bit) != 0) continue;
                var l = (output * (sbyte)_registers[at]) >> 7;
                var r = (output * (sbyte)_registers[at + 1]) >> 7;
                mainLeft = Clamp(mainLeft + l);
                mainRight = Clamp(mainRight + r);
                if ((_registers[0x4D] & bit) == 0) continue;
                echoLeft = Clamp(echoLeft + l);
                echoRight = Clamp(echoRight + r);
            }

            Echo(ref mainLeft, ref mainRight, echoLeft, echoRight);
            if ((_registers[0x6C] & 0x40) != 0) mainLeft = mainRight = 0;
            left = (short)mainLeft;
            right = (short)mainRight;
        }

        /// <summary>What a clip sounds like when the chip plays it as a sample, without everything else.</summary>
        public static AudioClip Play(AudioClip clip)
        {
            var step = clip.SampleRate / (double)SampleRate;
            var length = (int)(clip.Length / step);
            var channels = new float[clip.Channels.Length][];
            for (var c = 0; c < channels.Length; c++)
            {
                var source = clip.Channels[c];
                float Sample(int at) => source[at < 0 ? 0 : at >= source.Length ? source.Length - 1 : at];
                channels[c] = new float[length];
                for (var i = 0; i < length; i++)
                {
                    var place = i * step;
                    int at = (int)place, offset = (int)((place - at) * 256);
                    channels[c][i] = (Gauss[255 - offset] * Sample(at - 1) + Gauss[511 - offset] * Sample(at) + Gauss[256 + offset] * Sample(at + 1) + Gauss[offset] * Sample(at + 2)) / 2048f;
                }
            }
            return new AudioClip(SampleRate, channels) { LoopStart = clip.LoopStart < 0 ? -1 : (int)Math.Round(clip.LoopStart / step) };
        }

        private static int Interpolate(Voice voice)
        {
            var offset = voice.Fraction >> 4 & 0xFF;
            var at = voice.Position + (voice.Fraction >> 12);
            var s = voice.Samples;
            var output = (Gauss[255 - offset] * s[at % 12]) >> 11;
            output += (Gauss[511 - offset] * s[(at + 1) % 12]) >> 11;
            output += (Gauss[256 + offset] * s[(at + 2) % 12]) >> 11;
            output = (short)output;
            output += (Gauss[offset] * s[(at + 3) % 12]) >> 11;
            return Clamp(output) & ~1;
        }

        private void Decode(Voice voice, byte header)
        {
            var bits = _memory[(voice.Address + voice.Offset) & 0xFFFF] << 8 | _memory[(voice.Address + voice.Offset + 1) & 0xFFFF];
            for (var i = 0; i < 4; i++)
            {
                var s = voice.Samples;
                var older = s[(voice.Position + 10) % 12] >> 1;
                var old = s[(voice.Position + 11) % 12];
                s[voice.Position] = BrrCodec.Decode(header, (short)(bits << i * 4) >> 12, old, older);
                voice.Position = (voice.Position + 1) % 12;
            }
        }

        private void RunEnvelope(Voice voice, int at)
        {
            var envelope = voice.Envelope;
            if (voice.Stage == Stage.Release)
            {
                voice.Envelope = Math.Max(0, envelope - 8);
                return;
            }
            int rate, data = _registers[at + 6];
            var adsr = _registers[at + 5];
            if ((adsr & 0x80) != 0)
            {
                data = _registers[at + 6];
                if (voice.Stage != Stage.Attack)
                {
                    envelope--;
                    envelope -= envelope >> 8;
                    rate = voice.Stage == Stage.Decay ? (adsr >> 3 & 0x0E) + 0x10 : data & 31;
                }
                else
                {
                    rate = (adsr & 15) * 2 + 1;
                    envelope += rate < 31 ? 0x20 : 0x400;
                }
            }
            else
            {
                data = _registers[at + 7];
                var mode = data >> 5;
                if (mode < 4) { envelope = data * 16; rate = 31; }
                else
                {
                    rate = data & 31;
                    if (mode == 4) envelope -= 0x20;
                    else if (mode < 6) { envelope--; envelope -= envelope >> 8; }
                    else envelope += mode > 6 && voice.Hidden >= 0x600 ? 8 : 0x20;
                }
            }
            if (envelope >> 8 == data >> 5 && voice.Stage == Stage.Decay) voice.Stage = Stage.Sustain;
            voice.Hidden = envelope;
            if (envelope < 0 || envelope > 0x7FF)
            {
                envelope = envelope < 0 ? 0 : 0x7FF;
                if (voice.Stage == Stage.Attack) voice.Stage = Stage.Decay;
            }
            if (Due(rate)) voice.Envelope = envelope;
        }

        private void Echo(ref int mainLeft, ref int mainRight, int echoLeft, int echoRight)
        {
            var address = ((_registers[0x6D] << 8) + _echoOffset) & 0xFFFF;
            _echoIndex = (_echoIndex + 1) & 7;
            var result = new int[2];
            for (var side = 0; side < 2; side++)
            {
                _echo[side, _echoIndex] = (short)Word(address + side * 2) >> 1;
                var sum = 0;
                for (var tap = 0; tap < 7; tap++) sum += (_echo[side, (_echoIndex + 1 + tap) & 7] * (sbyte)_registers[0x0F + tap * 16]) >> 6;
                sum = (short)sum + (short)((_echo[side, _echoIndex] * (sbyte)_registers[0x7F]) >> 6);
                result[side] = Clamp(sum) & ~1;
            }
            mainLeft = Clamp((short)((mainLeft * (sbyte)_registers[0x0C]) >> 7) + (short)((result[0] * (sbyte)_registers[0x2C]) >> 7));
            mainRight = Clamp((short)((mainRight * (sbyte)_registers[0x1C]) >> 7) + (short)((result[1] * (sbyte)_registers[0x3C]) >> 7));
            if ((_registers[0x6C] & 0x20) == 0)
            {
                Store(address, Clamp(echoLeft + (short)((result[0] * (sbyte)_registers[0x0D]) >> 7)) & ~1);
                Store(address + 2, Clamp(echoRight + (short)((result[1] * (sbyte)_registers[0x0D]) >> 7)) & ~1);
            }
            if (_echoOffset == 0) _echoLength = (_registers[0x7D] & 15) * 0x800;
            _echoOffset += 4;
            if (_echoOffset >= _echoLength) _echoOffset = 0;
        }

        private void Store(int address, int value)
        {
            _memory[address & 0xFFFF] = (byte)value;
            _memory[(address + 1) & 0xFFFF] = (byte)(value >> 8);
        }
    }
}
