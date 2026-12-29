using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HexTools.Core;
using Microsoft.Win32;

namespace HexTools.Wpf
{
    /// <summary>One colour in the ROM.</summary>
    public class HexColorSwatch : Button, IFieldControl
    {
        private readonly ColorField _field = new ColorField();

        static HexColorSwatch()
        {
            DefaultStyleKeyProperty.OverrideMetadata(typeof(HexColorSwatch), new FrameworkPropertyMetadata(typeof(HexColorSwatch)));
        }

        public HexColorSwatch()
        {
            IsEnabled = FieldHost.InDesigner(this);
            _field.Loaded += (s, e) => ShowField();
        }

        public RomField Field => _field;
        public Rgb Color => _field.Value;

        [TypeConverter(typeof(HexIntConverter))]
        public int Offset
        {
            get => _field.Offset;
            set => _field.Offset = value;
        }

        private void ShowField()
        {
            IsEnabled = _field.IsAvailable;
            Background = _field.IsAvailable ? new SolidColorBrush(ToColor(_field.Value)) : null;
            ToolTip = _field.IsAvailable ? $"{_field.Value}  (SNES ${_field.Value.ToSnes():X4})" : null;
        }

        internal static Color ToColor(Rgb color) => System.Windows.Media.Color.FromRgb(color.R, color.G, color.B);

        public void SetColor(Rgb color)
        {
            if (!_field.SetValue(color)) FieldHost.Report(_field);
            ShowField();
        }

        protected override void OnClick()
        {
            base.OnClick();
            var color = ColorDialog.Ask(this, _field.Value);
            if (color.HasValue) SetColor(color.Value);
        }
    }

    /// <summary>A palette with import and export.</summary>
    public class HexPalette : ContentControl
    {
        private const string Filter = "GIMP palette|*.gpl|Palette file|*.pal|PNG image|*.png";
        private readonly UniformGrid _grid = new UniformGrid { Columns = 8 };
        private int _colors;

        static HexPalette()
        {
            DefaultStyleKeyProperty.OverrideMetadata(typeof(HexPalette), new FrameworkPropertyMetadata(typeof(HexPalette)));
        }

        public HexPalette()
        {
            Content = _grid;
            Colors = 16;
        }

        /// <summary>Returns the name which is suggested for an exported palette, without the extension.</summary>
        public Func<string> ExportName { get; set; }

        public int Colors
        {
            get => _colors;
            set
            {
                _colors = value;
                _grid.Children.Clear();
                for (int i = 0; i < value; i++)
                {
                    var swatch = new HexColorSwatch { Offset = i * 2 };
                    swatch.Field.Name = $"Color {i}";
                    _grid.Children.Add(swatch);
                }
            }
        }

        private IEnumerable<HexColorSwatch> Swatches => _grid.Children.OfType<HexColorSwatch>();

        public override void OnApplyTemplate()
        {
            base.OnApplyTemplate();
            if (GetTemplateChild("PART_Import") is ButtonBase import) import.Click += (s, e) => Import();
            if (GetTemplateChild("PART_Export") is ButtonBase export) export.Click += (s, e) => Export();
        }

        private void Import()
        {
            var dialog = new OpenFileDialog { Title = "Import palette", Filter = Filter + "|All palettes|*.gpl;*.pal;*.png", FilterIndex = 4 };
            if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
            try
            {
                var colors = Read(dialog.FileName);
                if (colors.Count < Colors) throw new FormatException($"The file has {colors.Count} colors, but {Colors} are needed.");
                var swatches = Swatches.ToList();
                RomDocument.Current.Group(new ChangeSource("Palette import", ((IChangeSource)swatches[0].Field).ChangeOwner), rom =>
                {
                    for (int i = 0; i < Colors; i++) swatches[i].SetColor(colors[i]);
                });
            }
            catch (Exception ex) when (ex is IOException || ex is FormatException || ex is NotSupportedException || ex is UnauthorizedAccessException || ex is OverflowException)
            {
                Dialog.Error(this, "The palette could not be imported", ex.Message);
            }
        }

        private static IReadOnlyList<Rgb> Read(string path)
        {
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".pal": return PaletteFile.FromPal(File.ReadAllBytes(path));
                case ".gpl": return PaletteFile.FromGimp(File.ReadAllText(path, PaletteFile.GimpEncoding));
                default: return ImageFile.ReadFirstRow(path);
            }
        }

        private void Export()
        {
            var dialog = new SaveFileDialog { Title = "Export palette", Filter = Filter, FileName = ExportName == null ? "" : ExportName() + ".gpl" };
            if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
            var colors = Swatches.Select(s => s.Color).ToList();
            try
            {
                switch (Path.GetExtension(dialog.FileName).ToLowerInvariant())
                {
                    case ".pal":
                        File.WriteAllBytes(dialog.FileName, PaletteFile.ToPal(colors));
                        break;
                    case ".gpl":
                        File.WriteAllText(dialog.FileName, PaletteFile.ToGimp(colors), PaletteFile.GimpEncoding);
                        break;
                    default:
                        var pixels = Enumerable.Range(0, colors.Count).Select(i => (byte)i).ToArray();
                        ImageFile.Save(ImageFile.ToBitmap(new IndexedImage(colors.Count, 1, pixels), colors), dialog.FileName);
                        break;
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Dialog.Error(this, "The palette could not be exported", ex.Message);
            }
        }
    }
}
