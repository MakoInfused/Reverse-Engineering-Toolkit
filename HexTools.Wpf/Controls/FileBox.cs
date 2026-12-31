using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using HexTools.Core;
using Microsoft.Win32;

namespace HexTools.Wpf
{
    /// <summary>A path which can be typed or picked. With a folder, it can also start there instead of at the drive.</summary>
    public sealed class FileBox : UserControl
    {
        private readonly TextBox _text = new TextBox { VerticalAlignment = VerticalAlignment.Center };
        private readonly Button _browse = new Button { Content = "Browse…", Margin = new Thickness(8, 0, 0, 0), ToolTip = "Picks the file" };
        private readonly Button _switch = new Button { Margin = new Thickness(8, 0, 0, 0), MinWidth = 104 };
        private string _folder;

        public FileBox()
        {
            Focusable = false;
            DockPanel.SetDock(_browse, Dock.Right);
            DockPanel.SetDock(_switch, Dock.Right);
            Content = new DockPanel { Children = { _switch, _browse, _text } };
            _text.TextChanged += (s, e) =>
            {
                ShowSwitch();
                TextChanged?.Invoke(this, EventArgs.Empty);
            };
            _browse.Click += (s, e) => Browse();
            _switch.Click += (s, e) => Switch();
            ShowSwitch();
        }

        public event EventHandler TextChanged;

        /// <summary>What is typed: a complete path, or one which starts at <see cref="Folder"/>.</summary>
        public string Text
        {
            get => _text.Text.Trim().Trim('"');
            set => _text.Text = value ?? "";
        }

        /// <summary>Where paths can start, or null when only complete ones make sense.</summary>
        public string Folder
        {
            get => _folder;
            set
            {
                // The file stays the same one.
                string path = FullPath;
                bool wasRelative = IsRelative;
                _folder = value;
                if (path != null && _folder != null && (wasRelative || RomProject.IsInside(_folder, path))) Text = RomProject.ToRelative(_folder, path);
                ShowSwitch();
            }
        }

        public string Title { get; set; } = "Choose a file";
        public string Filter { get; set; } = "All files|*.*";

        /// <summary>True for a file which is written, so it does not have to exist.</summary>
        public bool IsForSaving { get; set; }

        /// <summary>The complete path, or null when nothing valid is typed.</summary>
        public string FullPath
        {
            get
            {
                if (Text.Length == 0) return null;
                try { return Path.IsPathRooted(Text) ? Path.GetFullPath(Text) : _folder == null ? null : RomProject.Resolve(_folder, Text); }
                catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException) { return null; }
            }
        }

        private bool IsRelative
        {
            get
            {
                try { return Text.Length > 0 && !Path.IsPathRooted(Text); }
                catch (ArgumentException) { return false; }
            }
        }

        /// <summary>Takes a complete path. Files next to the project or below start at its folder, so that everything can be moved together.</summary>
        public void Pick(string path) => Text = _folder != null && RomProject.IsInside(_folder, path) ? RomProject.ToRelative(_folder, path) : path;

        private void Browse()
        {
            string path = FullPath, folder = path == null ? null : Path.GetDirectoryName(path);
            FileDialog dialog = IsForSaving ? (FileDialog)new SaveFileDialog { OverwritePrompt = false } : new OpenFileDialog();
            dialog.Title = Title;
            dialog.Filter = Filter;
            if (folder != null && Directory.Exists(folder)) dialog.InitialDirectory = folder;
            else if (_folder != null && Directory.Exists(_folder)) dialog.InitialDirectory = _folder;
            if (path != null) dialog.FileName = Path.GetFileName(path);
            if (dialog.ShowDialog(Window.GetWindow(this)) == true) Pick(dialog.FileName);
        }

        private void Switch()
        {
            string path = FullPath;
            if (path != null) Text = IsRelative ? path : RomProject.ToRelative(_folder, path);
        }

        private void ShowSwitch()
        {
            _switch.Visibility = _folder == null ? Visibility.Collapsed : Visibility.Visible;
            string path = FullPath;
            _switch.IsEnabled = path != null && _folder != null && (IsRelative || RomProject.ToRelative(_folder, path) != path);
            _switch.Content = IsRelative ? "Full path" : "Relative path";
            _switch.ToolTip = IsRelative ? "Stores the complete path, so that the project file can be moved on its own" : "Stores the path from the project file on, so that both can be moved together";
            _text.ToolTip = path;
        }
    }
}
