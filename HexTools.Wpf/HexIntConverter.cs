using System;
using System.ComponentModel;
using System.Globalization;
using HexTools.Core;

namespace HexTools.Wpf
{
    /// <summary>Lets offsets be written as 0x012345 in XAML.</summary>
    public sealed class HexIntConverter : TypeConverter
    {
        public override bool CanConvertFrom(ITypeDescriptorContext context, Type sourceType) => sourceType == typeof(string);

        public override object ConvertFrom(ITypeDescriptorContext context, CultureInfo culture, object value) =>
            value is string text ? HexConvert.ToInt(text) : base.ConvertFrom(context, culture, value);
    }
}
