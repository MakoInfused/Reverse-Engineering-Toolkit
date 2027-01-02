using System;

namespace HexTools.Core
{
    /// <summary>
    /// A value in the ROM. Knows where it is and how to read and write it, and nothing about how it is shown.
    /// UI controls hold a field, show it when <see cref="Loaded"/> is raised and call its setters for user input.
    /// </summary>
    public abstract class RomField : IChangeSource
    {
        public FieldContext Context { get; set; } = new FieldContext();
        public string Name { get; set; } = "";

        /// <summary>Distance from the enclosing scope.</summary>
        public int Offset { get; set; }

        /// <summary>False when there is no ROM or record, or the address is outside of the ROM.</summary>
        public bool IsAvailable { get; private set; }

        /// <summary>Why the field is not available or a value was refused, otherwise null.</summary>
        public string Error { get; protected set; }

        /// <summary>
        /// File offset including the header, as of the last <see cref="Load"/>. Writes always go there,
        /// even when another record is selected before a pending edit is accepted.
        /// </summary>
        public int Address { get; private set; }
        private string _owner = "";

        protected virtual int FindAddress() => Context.Address(Offset);

        protected RomDocument Rom => Context.Rom;

        public event EventHandler Loaded;

        string IChangeSource.ChangeName => Name;
        string IChangeSource.ChangeOwner => _owner;

        public void Load()
        {
            Error = null;
            IsAvailable = false;
            if (Context.IsReady)
            {
                try
                {
                    _owner = Context.OwnerName;
                    Address = FindAddress();
                    ReadValue();
                    IsAvailable = true;
                }
                catch (RomRangeException ex)
                {
                    Error = ex.Message;
                }
            }
            Loaded?.Invoke(this, EventArgs.Empty);
        }

        protected abstract void ReadValue();

        /// <summary>
        /// Returns false, with <see cref="Error"/> set, when the bytes do not fit. Fields set their value before this and take it back
        /// when it fails, because everything which follows the changes of the ROM looks at the value while this runs.
        /// </summary>
        protected bool WriteBytes(int address, byte[] bytes)
        {
            try
            {
                Rom.Write(this, address, bytes);
                Error = Rom.IsPreview ? RomDocument.PreviewMessage : null;
                return Error == null;
            }
            catch (RomRangeException ex)
            {
                Error = ex.Message;
                return false;
            }
        }
    }

    /// <summary>A whole number of 1 to 4 bytes. Also used for choices, where the number is the key of an item.</summary>
    public class NumberField : RomField
    {
        public int Length { get; set; } = 1;
        public Endian Endian { get; set; } = Endian.Little;
        public long Minimum { get; set; }
        public long Maximum { get; set; } = long.MaxValue;
        public long Value { get; private set; }

        /// <summary>The largest value which can be entered.</summary>
        public long EffectiveMaximum => Math.Min(Maximum, HexConvert.MaxValue(Length));

        protected override void ReadValue() => Value = HexConvert.ReadNumber(Rom.Read(Address, Length), Endian);

        public bool SetValue(long value)
        {
            if (!IsAvailable) return false;
            value = Math.Max(Minimum, Math.Min(EffectiveMaximum, value));
            if (value == Value) return true;
            long before = Value;
            Value = value;
            if (WriteBytes(Address, HexConvert.WriteNumber(value, Length, Endian))) return true;
            Value = before;
            return false;
        }
    }

    /// <summary>A location with the bytes that mean on and off. 0xA90A stands for the bytes A9 0A.</summary>
    public sealed class SwitchPatch
    {
        public int Offset { get; set; }
        public int Length { get; set; } = 1;
        public long On { get; set; } = 1;
        public long Off { get; set; }
    }

    /// <summary>An on/off option made of one or more patches. It is on when every patch is on.</summary>
    public sealed class SwitchField : RomField
    {
        public SwitchPatch[] Patches { get; set; } = new SwitchPatch[0];
        public bool Value { get; private set; }

        /// <summary>Supplies the number to write when switched off, instead of <see cref="SwitchPatch.Off"/>.</summary>
        public Func<long> OffValue { get; set; }

        protected override int FindAddress() => Context.Address(0);

        protected override void ReadValue()
        {
            Value = true;
            foreach (var patch in Patches)
                Value &= HexConvert.ReadNumber(Rom.Read(Address + patch.Offset, patch.Length), Endian.Big) == patch.On;
        }

        public bool SetValue(bool value)
        {
            if (!IsAvailable) return false;
            if (value == Value) return true;
            Value = value;
            try
            {
                Rom.Group(this, rom =>
                {
                    foreach (var patch in Patches)
                    {
                        long number = value ? patch.On : OffValue?.Invoke() ?? patch.Off;
                        rom.Write(this, Address + patch.Offset, HexConvert.WriteNumber(number, patch.Length, Endian.Big));
                    }
                });
                return true;
            }
            catch (RomRangeException ex)
            {
                Error = ex.Message;
                Value = !value;
                return false;
            }
        }
    }

    /// <summary>Eight flags in one byte. Flag 0 is the highest bit.</summary>
    public sealed class FlagsField : RomField
    {
        public byte Value { get; private set; }

        protected override void ReadValue() => Value = Rom.Read(Address, 1)[0];

        public bool this[int flag] => (Value & 0x80 >> flag) != 0;

        public bool Set(int flag, bool on)
        {
            if (!IsAvailable) return false;
            byte before = Value;
            Value = (byte)(on ? Value | 0x80 >> flag : Value & ~(0x80 >> flag));
            if (WriteBytes(Address, new[] { Value })) return true;
            Value = before;
            return false;
        }
    }

    /// <summary>One bit of a run of bits shared between records. Bit 0 is the lowest bit.</summary>
    public sealed class PackedFlagField : RomField
    {
        /// <summary>Added to the record number, for tables which start in the middle of a byte.</summary>
        public int Order { get; set; }
        public bool Value { get; private set; }
        private int _mask;

        protected override int FindAddress() => Context.Address(Offset, Order);

        protected override void ReadValue()
        {
            _mask = 1 << Context.BitIndex(Order);
            Value = (Rom.Read(Address, 1)[0] & _mask) != 0;
        }

        public bool SetValue(bool on)
        {
            if (!IsAvailable) return false;
            byte value = Rom.Read(Address, 1)[0];
            value = (byte)(on ? value | _mask : value & ~_mask);
            bool before = Value;
            Value = on;
            if (WriteBytes(Address, new[] { value })) return true;
            Value = before;
            return false;
        }
    }

    /// <summary>A SNES colour: 15 bits, 0bbbbbgg gggrrrrr.</summary>
    public sealed class ColorField : RomField
    {
        public Rgb Value { get; private set; }

        protected override void ReadValue() => Value = Rgb.FromSnes((ushort)HexConvert.ReadNumber(Rom.Read(Address, 2), Endian.Little));

        public bool SetValue(Rgb color)
        {
            if (!IsAvailable) return false;
            ushort snes = color.ToSnes();
            var before = Value;
            Value = Rgb.FromSnes(snes);
            if (WriteBytes(Address, HexConvert.WriteNumber(snes, 2, Endian.Little))) return true;
            Value = before;
            return false;
        }
    }
}
