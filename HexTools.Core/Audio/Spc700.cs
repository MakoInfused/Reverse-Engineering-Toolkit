using System;

namespace HexTools.Core.Audio
{
    /// <summary>
    /// The sound processor of the SNES with its 64 KB of memory, three timers and the four ports to the main processor.
    /// It runs whatever program is in its memory; nothing in here knows any game.
    /// </summary>
    public sealed class Spc700
    {
        /// <summary>Cycles of the processor for each sample of the <see cref="SnesDsp"/>.</summary>
        public const int CyclesPerSample = 32;

        private static readonly byte[] Cycles =
        {
            2,8,4,5,3,4,3,6,2,6,5,4,5,4,6,8, 2,8,4,5,4,5,5,6,5,5,6,5,2,2,4,6,
            2,8,4,5,3,4,3,6,2,6,5,4,5,4,5,4, 2,8,4,5,4,5,5,6,5,5,6,5,2,2,3,8,
            2,8,4,5,3,4,3,6,2,6,4,4,5,4,6,6, 2,8,4,5,4,5,5,6,5,5,4,5,2,2,4,3,
            2,8,4,5,3,4,3,6,2,6,4,4,5,4,5,5, 2,8,4,5,4,5,5,6,5,5,5,5,2,2,3,6,
            2,8,4,5,3,4,3,6,2,6,5,4,5,2,4,5, 2,8,4,5,4,5,5,6,5,5,5,5,2,2,12,5,
            3,8,4,5,3,4,3,6,2,6,4,4,5,2,4,4, 2,8,4,5,4,5,5,6,5,5,5,5,2,2,3,4,
            3,8,4,5,4,5,4,7,2,5,6,4,5,2,4,9, 2,8,4,5,5,6,6,7,4,5,5,5,2,2,6,3,
            2,8,4,5,3,4,3,6,2,4,5,3,4,3,4,3, 2,8,4,5,4,5,5,6,3,4,5,4,2,2,4,3
        };

        private readonly int[] _timerTarget = new int[3], _timerStage = new int[3], _timerCount = new int[3], _timerOut = new int[3];
        private int _control, _dspAddress, _debt, _extra;
        private bool _stopped;

        private int _pc, _a, _x, _y, _sp;
        private bool _n, _v, _p, _b, _h, _i, _z, _c;

        public Spc700()
        {
            Memory = new byte[0x10000];
            Dsp = new SnesDsp(Memory);
        }

        /// <summary>The memory of the sound processor. Fill it before <see cref="Start"/>.</summary>
        public byte[] Memory { get; }

        /// <summary>The chip which plays the samples.</summary>
        public SnesDsp Dsp { get; }

        /// <summary>What the main processor writes into the four ports.</summary>
        public byte[] Input { get; } = new byte[4];

        /// <summary>What the main processor reads from the four ports.</summary>
        public byte[] Output { get; } = new byte[4];

        /// <summary>Starts the program at an address.</summary>
        public void Start(int address)
        {
            _pc = address & 0xFFFF;
            _a = _x = _y = 0;
            _sp = 0xEF;
            _n = _v = _p = _b = _h = _i = _z = _c = _stopped = false;
            _control = 0x80;
            _debt = 0;
            Array.Clear(_timerTarget, 0, 3);
            Array.Clear(_timerStage, 0, 3);
            Array.Clear(_timerCount, 0, 3);
            Array.Clear(_timerOut, 0, 3);
        }

        /// <summary>Runs the processor for one sample and returns what is heard.</summary>
        public void NextSample(out short left, out short right)
        {
            _debt += CyclesPerSample;
            while (_debt > 0)
            {
                var used = _stopped ? CyclesPerSample : Step();
                _debt -= used;
                Tick(used);
            }
            Dsp.NextSample(out left, out right);
        }

        private void Tick(int cycles)
        {
            for (var t = 0; t < 3; t++)
            {
                var length = t == 2 ? 16 : 128;
                _timerStage[t] += cycles;
                while (_timerStage[t] >= length)
                {
                    _timerStage[t] -= length;
                    if ((_control & (1 << t)) == 0) continue;
                    _timerCount[t] = (_timerCount[t] + 1) & 0xFF;
                    if (_timerCount[t] != _timerTarget[t]) continue;
                    _timerCount[t] = 0;
                    _timerOut[t] = (_timerOut[t] + 1) & 15;
                }
            }
        }

        private int Read(int address)
        {
            address &= 0xFFFF;
            if (address < 0xF0 || address > 0xFF) return Memory[address];
            switch (address)
            {
                case 0xF2: return _dspAddress;
                case 0xF3: return Dsp.Read(_dspAddress & 0x7F);
                case 0xF4: case 0xF5: case 0xF6: case 0xF7: return Input[address - 0xF4];
                case 0xF8: case 0xF9: return Memory[address];
                case 0xFD: case 0xFE: case 0xFF:
                    var value = _timerOut[address - 0xFD];
                    _timerOut[address - 0xFD] = 0;
                    return value;
                default: return 0;
            }
        }

        private void Write(int address, int value)
        {
            address &= 0xFFFF;
            Memory[address] = (byte)value;
            if (address < 0xF0 || address > 0xFF) return;
            switch (address)
            {
                case 0xF1:
                    for (var t = 0; t < 3; t++)
                        if ((value & (1 << t)) != 0 && (_control & (1 << t)) == 0) _timerCount[t] = _timerOut[t] = 0;
                    if ((value & 0x10) != 0) Input[0] = Input[1] = 0;
                    if ((value & 0x20) != 0) Input[2] = Input[3] = 0;
                    _control = value;
                    break;
                case 0xF2: _dspAddress = value; break;
                case 0xF3: if (_dspAddress < 0x80) Dsp.Write(_dspAddress, value); break;
                case 0xF4: case 0xF5: case 0xF6: case 0xF7: Output[address - 0xF4] = (byte)value; break;
                case 0xFA: case 0xFB: case 0xFC: _timerTarget[address - 0xFA] = value; break;
            }
        }

        private int Fetch() { var value = Memory[_pc]; _pc = (_pc + 1) & 0xFFFF; return value; }
        private int FetchWord() { var low = Fetch(); return low | Fetch() << 8; }
        private int Page(int offset) => (_p ? 0x100 : 0) | (offset & 0xFF);
        private int ReadPageWord(int offset) => Read(Page(offset)) | Read(Page(offset + 1)) << 8;
        private int ReadWord(int address) => Read(address) | Read(address + 1) << 8;
        private void Push(int value) { Memory[0x100 | _sp] = (byte)value; _sp = (_sp - 1) & 0xFF; }
        private int Pop() { _sp = (_sp + 1) & 0xFF; return Memory[0x100 | _sp]; }
        private void PushWord(int value) { Push(value >> 8); Push(value); }
        private int PopWord() { var low = Pop(); return low | Pop() << 8; }
        private int Flag(int value) { value &= 0xFF; _n = value > 127; _z = value == 0; return value; }

        private int Status
        {
            get => (_n ? 128 : 0) | (_v ? 64 : 0) | (_p ? 32 : 0) | (_b ? 16 : 0) | (_h ? 8 : 0) | (_i ? 4 : 0) | (_z ? 2 : 0) | (_c ? 1 : 0);
            set
            {
                _n = (value & 128) != 0; _v = (value & 64) != 0; _p = (value & 32) != 0; _b = (value & 16) != 0;
                _h = (value & 8) != 0; _i = (value & 4) != 0; _z = (value & 2) != 0; _c = (value & 1) != 0;
            }
        }

        /// <summary>Arithmetic of the eight columns which share one layout: OR, AND, EOR, CMP, ADC, SBC.</summary>
        private int Operate(int kind, int a, int b)
        {
            switch (kind)
            {
                case 0: return Flag(a | b);
                case 1: return Flag(a & b);
                case 2: return Flag(a ^ b);
                case 3: _c = a >= b; Flag(a - b); return a;
                case 4: return Add(a, b);
                default: return Add(a, b ^ 0xFF);
            }
        }

        private int Add(int a, int b)
        {
            var sum = a + b + (_c ? 1 : 0);
            _h = ((a ^ b ^ sum) & 16) != 0;
            _v = (~(a ^ b) & (a ^ sum) & 128) != 0;
            _c = sum > 255;
            return Flag(sum);
        }

        private int Shift(int kind, int value)
        {
            var carry = _c ? 1 : 0;
            switch (kind)
            {
                case 0: _c = value > 127; return Flag(value << 1);
                case 1: _c = value > 127; return Flag(value << 1 | carry);
                case 2: _c = (value & 1) != 0; return Flag(value >> 1);
                default: _c = (value & 1) != 0; return Flag(value >> 1 | carry << 7);
            }
        }

        private void Branch(bool taken)
        {
            var offset = (sbyte)Fetch();
            if (!taken) return;
            _pc = (_pc + offset) & 0xFFFF;
            _extra = 2;
        }

        /// <summary>The address of the operand of the columns 4 to 7 and 14 to 17.</summary>
        private int Operand(int column)
        {
            switch (column)
            {
                case 0x04: return Page(Fetch());
                case 0x05: return FetchWord();
                case 0x06: return Page(_x);
                case 0x07: return ReadPageWord(Fetch() + _x);
                case 0x14: return Page(Fetch() + _x);
                case 0x15: return FetchWord() + _x;
                case 0x16: return FetchWord() + _y;
                default: return ReadPageWord(Fetch()) + _y;
            }
        }

        private int Step()
        {
            var op = Fetch();
            _extra = 0;
            Execute(op);
            return Cycles[op] + _extra;
        }

        private void Execute(int op)
        {
            var column = op & 0x1F;
            var row = op >> 5;
            int address, value, other;

            if ((op & 15) == 1) { PushWord(_pc); _pc = ReadWord(0xFFDE - (op >> 4) * 2); return; }
            if ((op & 15) == 2)
            {
                address = Page(Fetch());
                value = Read(address);
                Write(address, (op & 0x10) == 0 ? value | 1 << row : value & ~(1 << row));
                return;
            }
            if ((op & 15) == 3)
            {
                value = Read(Page(Fetch()));
                Branch((value >> row & 1) == ((op & 0x10) == 0 ? 1 : 0));
                return;
            }
            if (row < 6)
            {
                switch (column)
                {
                    case 0x04: case 0x05: case 0x06: case 0x07: case 0x14: case 0x15: case 0x16: case 0x17:
                        _a = Operate(row, _a, Read(Operand(column))); return;
                    case 0x08: _a = Operate(row, _a, Fetch()); return;
                    case 0x09:
                        value = Read(Page(Fetch())); address = Page(Fetch());
                        other = Operate(row, Read(address), value);
                        if (row != 3) Write(address, other);
                        return;
                    case 0x18:
                        value = Fetch(); address = Page(Fetch());
                        other = Operate(row, Read(address), value);
                        if (row != 3) Write(address, other);
                        return;
                    case 0x19:
                        value = Read(Page(_y)); address = Page(_x);
                        other = Operate(row, Read(address), value);
                        if (row != 3) Write(address, other);
                        return;
                }
            }
            if (row < 4)
            {
                switch (column)
                {
                    case 0x0B: address = Page(Fetch()); Write(address, Shift(row, Read(address))); return;
                    case 0x0C: address = FetchWord(); Write(address, Shift(row, Read(address))); return;
                    case 0x1B: address = Page(Fetch() + _x); Write(address, Shift(row, Read(address))); return;
                    case 0x1C: _a = Shift(row, _a); return;
                }
            }
            switch (op)
            {
                case 0x00: return;
                case 0x20: _p = false; return;
                case 0x40: _p = true; return;
                case 0x60: _c = false; return;
                case 0x80: _c = true; return;
                case 0xA0: _i = true; return;
                case 0xC0: _i = false; return;
                case 0xE0: _v = _h = false; return;
                case 0xED: _c = !_c; return;

                case 0x10: Branch(!_n); return;
                case 0x30: Branch(_n); return;
                case 0x50: Branch(!_v); return;
                case 0x70: Branch(_v); return;
                case 0x90: Branch(!_c); return;
                case 0xB0: Branch(_c); return;
                case 0xD0: Branch(!_z); return;
                case 0xF0: Branch(_z); return;
                case 0x2F: Branch(true); _extra = 0; return;
                case 0x2E: value = Read(Page(Fetch())); Branch(_a != value); return;
                case 0xDE: value = Read(Page(Fetch() + _x)); Branch(_a != value); return;
                case 0x6E: address = Page(Fetch()); value = (Read(address) - 1) & 0xFF; Write(address, value); Branch(value != 0); return;
                case 0xFE: _y = (_y - 1) & 0xFF; Branch(_y != 0); return;

                case 0x0A: case 0x2A: case 0x4A: case 0x6A: case 0x8A: case 0xAA: case 0xCA: case 0xEA: BitOperation(row); return;

                case 0x0D: Push(Status); return;
                case 0x2D: Push(_a); return;
                case 0x4D: Push(_x); return;
                case 0x6D: Push(_y); return;
                case 0x8E: Status = Pop(); return;
                case 0xAE: _a = Pop(); return;
                case 0xCE: _x = Pop(); return;
                case 0xEE: _y = Pop(); return;

                case 0x0E: address = FetchWord(); value = Read(address); Flag(_a - value); Write(address, value | _a); return;
                case 0x4E: address = FetchWord(); value = Read(address); Flag(_a - value); Write(address, value & ~_a); return;
                case 0x0F: PushWord(_pc); Push(Status); _b = true; _i = false; _pc = ReadWord(0xFFDE); return;
                case 0x1F: _pc = ReadWord(FetchWord() + _x); return;
                case 0x5F: _pc = FetchWord(); return;
                case 0x3F: address = FetchWord(); PushWord(_pc); _pc = address; return;
                case 0x4F: address = 0xFF00 | Fetch(); PushWord(_pc); _pc = address; return;
                case 0x6F: _pc = PopWord(); return;
                case 0x7F: Status = Pop(); _pc = PopWord(); return;
                case 0xEF: case 0xFF: _stopped = true; return;

                case 0x1A: case 0x3A:
                    address = Fetch();
                    value = (ReadPageWord(address) + (op == 0x1A ? -1 : 1)) & 0xFFFF;
                    WritePageWord(address, value); FlagWord(value); return;
                case 0x5A: value = (_y << 8 | _a) - ReadPageWord(Fetch()); _c = value >= 0; FlagWord(value & 0xFFFF); return;
                case 0x7A: AddWord(ReadPageWord(Fetch()), false); return;
                case 0x9A: AddWord(ReadPageWord(Fetch()), true); return;
                case 0xBA: value = ReadPageWord(Fetch()); _a = value & 0xFF; _y = value >> 8; FlagWord(value); return;
                case 0xDA: WritePageWord(Fetch(), _y << 8 | _a); return;

                case 0x1D: _x = Flag(_x - 1); return;
                case 0x3D: _x = Flag(_x + 1); return;
                case 0xDC: _y = Flag(_y - 1); return;
                case 0xFC: _y = Flag(_y + 1); return;
                case 0x9C: _a = Flag(_a - 1); return;
                case 0xBC: _a = Flag(_a + 1); return;
                case 0x8B: address = Page(Fetch()); Write(address, Flag(Read(address) - 1)); return;
                case 0x8C: address = FetchWord(); Write(address, Flag(Read(address) - 1)); return;
                case 0x9B: address = Page(Fetch() + _x); Write(address, Flag(Read(address) - 1)); return;
                case 0xAB: address = Page(Fetch()); Write(address, Flag(Read(address) + 1)); return;
                case 0xAC: address = FetchWord(); Write(address, Flag(Read(address) + 1)); return;
                case 0xBB: address = Page(Fetch() + _x); Write(address, Flag(Read(address) + 1)); return;

                case 0x1E: Compare(_x, Read(FetchWord())); return;
                case 0x3E: Compare(_x, Read(Page(Fetch()))); return;
                case 0xC8: Compare(_x, Fetch()); return;
                case 0x5E: Compare(_y, Read(FetchWord())); return;
                case 0x7E: Compare(_y, Read(Page(Fetch()))); return;
                case 0xAD: Compare(_y, Fetch()); return;

                case 0x5D: _x = Flag(_a); return;
                case 0x7D: _a = Flag(_x); return;
                case 0x9D: _x = Flag(_sp); return;
                case 0xBD: _sp = _x; return;
                case 0xDD: _a = Flag(_y); return;
                case 0xFD: _y = Flag(_a); return;

                case 0x8D: _y = Flag(Fetch()); return;
                case 0xCD: _x = Flag(Fetch()); return;
                case 0xE8: _a = Flag(Fetch()); return;
                case 0x8F: value = Fetch(); Write(Page(Fetch()), value); return;
                case 0xFA: value = Read(Page(Fetch())); Write(Page(Fetch()), value); return;

                case 0x9E: Divide(); return;
                case 0xCF: value = _y * _a; _a = value & 0xFF; _y = Flag(value >> 8); return;
                case 0x9F: _a = Flag(_a >> 4 | _a << 4); return;
                case 0xDF:
                    if (_c || _a > 0x99) { _a = (_a + 0x60) & 0xFF; _c = true; }
                    if (_h || (_a & 15) > 9) _a = (_a + 6) & 0xFF;
                    Flag(_a); return;
                case 0xBE:
                    if (!_c || _a > 0x99) { _a = (_a - 0x60) & 0xFF; _c = false; }
                    if (!_h || (_a & 15) > 9) _a = (_a - 6) & 0xFF;
                    Flag(_a); return;

                case 0xAF: Write(Page(_x), _a); _x = (_x + 1) & 0xFF; return;
                case 0xBF: _a = Flag(Read(Page(_x))); _x = (_x + 1) & 0xFF; return;

                case 0xC4: case 0xC5: case 0xC6: case 0xC7: case 0xD4: case 0xD5: case 0xD6: case 0xD7: Write(Operand(column), _a); return;
                case 0xE4: case 0xE5: case 0xE6: case 0xE7: case 0xF4: case 0xF5: case 0xF6: case 0xF7: _a = Flag(Read(Operand(column))); return;
                case 0xC9: Write(FetchWord(), _x); return;
                case 0xD8: Write(Page(Fetch()), _x); return;
                case 0xD9: Write(Page(Fetch() + _y), _x); return;
                case 0xCB: Write(Page(Fetch()), _y); return;
                case 0xCC: Write(FetchWord(), _y); return;
                case 0xDB: Write(Page(Fetch() + _x), _y); return;
                case 0xE9: _x = Flag(Read(FetchWord())); return;
                case 0xF8: _x = Flag(Read(Page(Fetch()))); return;
                case 0xF9: _x = Flag(Read(Page(Fetch() + _y))); return;
                case 0xEB: _y = Flag(Read(Page(Fetch()))); return;
                case 0xEC: _y = Flag(Read(FetchWord())); return;
                case 0xFB: _y = Flag(Read(Page(Fetch() + _x))); return;
            }
        }

        private void Compare(int a, int b) { _c = a >= b; Flag(a - b); }
        private void FlagWord(int value) { _n = (value & 0x8000) != 0; _z = value == 0; }
        private void WritePageWord(int offset, int value) { Write(Page(offset), value & 0xFF); Write(Page(offset + 1), value >> 8 & 0xFF); }

        private void AddWord(int value, bool subtract)
        {
            _c = subtract;
            if (subtract) value ^= 0xFFFF;
            var low = Add(_a, value & 0xFF);
            _y = Add(_y, value >> 8);
            _a = low;
            FlagWord(_y << 8 | _a);
        }

        private void Divide()
        {
            _h = (_y & 15) >= (_x & 15);
            _v = _y >= _x;
            var ya = _y << 8 | _a;
            if (_y < _x << 1) { _a = ya / Math.Max(1, _x); _y = ya % Math.Max(1, _x); }
            else { _a = 255 - (ya - (_x << 9)) / (256 - _x); _y = _x + (ya - (_x << 9)) % (256 - _x); }
            _y &= 0xFF;
            _a = Flag(_a);
        }

        private void BitOperation(int kind)
        {
            var operand = FetchWord();
            var address = operand & 0x1FFF;
            var bit = operand >> 13;
            var value = Read(address);
            var set = (value >> bit & 1) != 0;
            switch (kind)
            {
                case 0: _c |= set; break;
                case 1: _c |= !set; break;
                case 2: _c &= set; break;
                case 3: _c &= !set; break;
                case 4: _c ^= set; break;
                case 5: _c = set; break;
                case 6: Write(address, _c ? value | 1 << bit : value & ~(1 << bit)); break;
                default: Write(address, value ^ 1 << bit); break;
            }
        }
    }
}
