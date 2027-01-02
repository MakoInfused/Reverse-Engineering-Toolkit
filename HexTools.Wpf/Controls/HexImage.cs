using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using HexTools.Core;
using Microsoft.Win32;

namespace HexTools.Wpf
{
    public sealed class ImageConflictEventArgs : EventArgs
    {
        public ImageConflictEventArgs(ImageConflict conflict) => Conflict = conflict;

        public ImageConflict Conflict { get; }

        /// <summary>Set by the handler when the problem was dealt with, including telling the user.</summary>
        public bool Handled { get; set; }
    }

    /// <summary>Shows tile graphics, with export, import and drag and drop.</summary>
    [TemplatePart(Name = "PART_Image", Type = typeof(Image))]
    public class HexImage : Control, IFieldControl
    {
        private static readonly DependencyPropertyKey MessageKey =
            DependencyProperty.RegisterReadOnly(nameof(Message), typeof(string), typeof(HexImage), new PropertyMetadata(null));
        public static readonly DependencyProperty MessageProperty = MessageKey.DependencyProperty;
        public static readonly DependencyProperty HeaderProperty =
            DependencyProperty.Register(nameof(Header), typeof(string), typeof(HexImage), new PropertyMetadata("Sprite"));
        public static readonly DependencyProperty IsPreviewProperty =
            DependencyProperty.Register(nameof(IsPreview), typeof(bool), typeof(HexImage), new PropertyMetadata(false));

        private readonly ImageField _field = new ImageField();
        private Image _image;
        private double _zoom = 3;

        static HexImage()
        {
            DefaultStyleKeyProperty.OverrideMetadata(typeof(HexImage), new FrameworkPropertyMetadata(typeof(HexImage)));
        }

        public HexImage()
        {
            AllowDrop = true;
            Parts.CollectionChanged += (s, e) =>
            {
                _field.Parts.Clear();
                foreach (var part in Parts) _field.Parts.Add(part);
            };
            _field.Loaded += (s, e) => ShowField();
        }

        public RomField Field => _field;
        public ImageField Picture => _field;
        public ObservableCollection<SpritePart> Parts { get; } = new ObservableCollection<SpritePart>();

        public string Header
        {
            get => (string)GetValue(HeaderProperty);
            set => SetValue(HeaderProperty, value);
        }

        /// <summary>Shown when there is no image.</summary>
        public string Message => (string)GetValue(MessageProperty);

        [TypeConverter(typeof(HexIntConverter))]
        public int Offset
        {
            get => _field.Offset;
            set => _field.Offset = value;
        }

        public int SheetHeight
        {
            get => _field.SheetHeight;
            set => _field.SheetHeight = value;
        }

        public bool Single
        {
            get => _field.Single;
            set => _field.Single = value;
        }

        public double Zoom
        {
            get => _zoom;
            set
            {
                _zoom = value;
                ShowSize();
            }
        }

        /// <summary>Returns the name which is suggested for an exported image, without the extension.</summary>
        public Func<string> ExportName { get; set; }

        /// <summary>Only shows the graphics, for a page where they are not changed.</summary>
        public bool IsPreview { get => (bool)GetValue(IsPreviewProperty); set => SetValue(IsPreviewProperty, value); }

        /// <summary>Raised when the user has chosen another place to start at, with a right click on the picture. Without a handler there is no such menu.</summary>
        public event EventHandler<int> OffsetPicked;

        /// <summary>Raised when an imported image does not fit into the space of the original.</summary>
        public event EventHandler<ImageConflictEventArgs> ImportConflict;

        public override void OnApplyTemplate()
        {
            base.OnApplyTemplate();
            _image = GetTemplateChild("PART_Image") as Image;
            if (_image != null)
                _image.MouseRightButtonUp += (s, e) =>
                {
                    var point = e.GetPosition(_image);
                    if (CreateMenu((int)(point.X / Zoom), (int)(point.Y / Zoom)) is ContextMenu menu) menu.IsOpen = e.Handled = true;
                };
            if (GetTemplateChild("PART_Import") is ButtonBase import) import.Click += (s, e) => Import();
            if (GetTemplateChild("PART_Export") is ButtonBase export) export.Click += (s, e) => Export();
            ShowField();
        }

        /// <summary>The menu for a pixel of the picture, or null when there is nothing to choose.</summary>
        public ContextMenu CreateMenu(int x, int y)
        {
            if (OffsetPicked == null) return null;
            var menu = new ContextMenu { PlacementTarget = _image };
            void AddOffset(string text, string hint, int offset)
            {
                if (offset < 0) return;
                var item = new MenuItem { Header = $"{text} ({HexConvert.ToAddress(offset)})", ToolTip = hint, IsEnabled = offset != Offset };
                item.Click += (s, e) => OffsetPicked?.Invoke(this, offset);
                menu.Items.Add(item);
            }
            if (_field.Compression != null) AddOffset("Start at this block", "The compressed block with this pixel becomes the first one", _field.FindOffset(x, y, true));
            else
            {
                AddOffset("Start at this pixel", "The row with this pixel becomes the first one of the first tile. This also helps when the tiles look shifted.", _field.FindOffset(x, y, false));
                AddOffset("Start at this tile", "This tile becomes the first one", _field.FindOffset(x, y, true));
            }
            return menu.Items.Count > 0 ? menu : null;
        }

        public void Reload()
        {
            FieldHost.Load(this, _field);
        }

        private void ShowField()
        {
            bool hasImage = _field.IsAvailable && _field.Image != null;
            SetValue(MessageKey, hasImage && _field.Error == null ? null : _field.Error ?? "No image");
            if (_image == null) return;
            _image.Source = hasImage ? ImageFile.ToBitmap(_field.Image, _field.Palette) : null;
            ShowSize();
        }

        private void ShowSize()
        {
            if (_image == null || _field.Image == null) return;
            _image.Width = _field.Image.Width * Zoom;
            _image.Height = _field.Image.Height * Zoom;
        }

        public void Export()
        {
            if (_field.Image == null) return;
            var dialog = new SaveFileDialog { Title = "Export image", Filter = ImageFile.SaveFilter, FileName = ExportName == null ? "" : ExportName() + ".png" };
            if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
            try { ImageFile.Save(ImageFile.ToBitmap(_field.Image, _field.Palette), dialog.FileName); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Dialog.Error(this, "The image could not be exported", ex.Message); }
        }

        public void Import()
        {
            if (_field.Image == null) return;
            var dialog = new OpenFileDialog { Title = "Import image", Filter = ImageFile.OpenFilter };
            if (dialog.ShowDialog(Window.GetWindow(this)) == true) Import(dialog.FileName);
        }

        public void Import(string path)
        {
            if (_field.Image == null) return;
            try
            {
                if (_field.Import(ImageFile.ReadIndexed(path, _field.Palette), out var conflict)) return;
                if (conflict != null && ImportConflict != null)
                {
                    var args = new ImageConflictEventArgs(conflict);
                    ImportConflict(this, args);
                    if (args.Handled) return;
                }
                Dialog.Error(this, "The image was not imported", _field.Error ?? "There is no image to replace.");
            }
            catch (Exception ex) when (ex is IOException || ex is FormatException || ex is NotSupportedException || ex is UnauthorizedAccessException)
            {
                Dialog.Error(this, "The image was not imported", ex.Message);
            }
        }

        protected override void OnDragOver(DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        protected override void OnDrop(DragEventArgs e)
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length == 1) Import(files[0]);
            e.Handled = true;
        }
    }
}
