using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using HexTools.Core;

namespace HexTools.Wpf
{
    /// <summary>What an editor brings for its project files.</summary>
    public sealed class ProjectFileKind
    {
        /// <summary>With the dot, such as ".rom-project".</summary>
        public string Extension { get; set; }
        public string Name { get; set; } = "Projects";
        public string RomFilter { get; set; } = "All files|*.*";
        public string Filter => $"{Name}|*{Extension}";
    }

    /// <summary>Creates a project file, or changes what an existing one points to.</summary>
    public sealed class ProjectDialog : DialogWindow
    {
        private readonly RomProject _project;
        private readonly ProjectFileKind _kind;
        private readonly bool _isNew;
        private readonly string _openRom;
        private readonly CheckBox _useOpenRom;
        private readonly TextBlock _problem = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed };
        private readonly TextBlock _patchHint = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, -6, 0, 12) };

        /// <param name="project">Is only changed when the dialog is accepted. Its path is null for a new one.</param>
        /// <param name="openRom">The ROM which is open and whose changes a new project can take over, or null.</param>
        public ProjectDialog(DependencyObject owner, RomProject project, ProjectFileKind kind, string openRom = null)
            : base(owner, project.Path == null ? "New project" : "Project settings")
        {
            _project = project;
            _kind = kind;
            _isNew = project.Path == null;
            _openRom = openRom;
            MinWidth = MaxWidth = 720;
            AddMessage("The base ROM is never changed. All changes are stored in the patch.");
            Add(new Border { Height = 14 });

            if (_isNew)
            {
                File = AddFile("Project file", "Where the project is saved", "Save the project as", kind.Filter, true);
                File.TextChanged += (s, e) => FollowProject();
            }
            Rom = AddFile("Base ROM", "The ROM without your changes", "Choose the base ROM", kind.RomFilter, false);
            Patch = AddFile("Patch", "The file with your changes. It can be a new one, or one which you already have.", "Choose the patch", PatchFormats.Filter, true);
            _patchHint.SetResourceReference(StyleProperty, "Hex.Hint");
            Add(_patchHint);
            if (_isNew && openRom != null)
            {
                _useOpenRom = new CheckBox
                {
                    Content = $"Start with the changes in {System.IO.Path.GetFileName(openRom)}", Margin = new Thickness(0, 0, 0, 14),
                    ToolTip = "Compares the ROM which is open now, including what is not saved yet, with the base ROM. What is different becomes the patch."
                };
                _useOpenRom.Click += (s, e) => ShowState();
                Add(_useOpenRom);
            }
            Emulator = AddFile("Emulator (optional)", "The program which plays the ROM when you test it", "Choose the emulator", "Programs|*.exe|All files|*.*", false);
            Arguments = new TextBox { ToolTip = $"What the emulator gets when it starts. {Core.Emulator.RomPlaceholder} stands for the ROM to test. Snes9x needs nothing else, and -fullscreen in front of it starts without a window." };
            Add(new HexField { Header = "Arguments for the emulator", ToolTip = Arguments.ToolTip, Content = Arguments, Width = double.NaN, HorizontalAlignment = HorizontalAlignment.Stretch });
            _problem.SetResourceReference(TextBlock.ForegroundProperty, "Hex.Error");
            Add(_problem);

            string folder = _isNew ? null : System.IO.Path.GetDirectoryName(project.Path);
            foreach (var box in new[] { Rom, Patch, Emulator })
            {
                box.Folder = folder;
                box.TextChanged += (s, e) => ShowState();
            }
            Rom.Text = project.BaseRom;
            Patch.Text = project.Patch;
            Emulator.Text = project.Emulator;
            Arguments.Text = string.IsNullOrWhiteSpace(project.EmulatorArguments) ? Core.Emulator.DefaultArguments : project.EmulatorArguments;
            ShowState();
            AddButton(_isNew ? "Create" : "Save", true, false, Accept);
            AddButton("Cancel", false, true);
        }

        public FileBox File { get; }
        public FileBox Rom { get; }
        public FileBox Patch { get; }
        public FileBox Emulator { get; }
        public TextBox Arguments { get; }

        /// <summary>True when the patch has to be made from the ROM which was open.</summary>
        public bool UsesOpenRom
        {
            get => _useOpenRom != null && _useOpenRom.IsEnabled && _useOpenRom.IsChecked == true;
            set
            {
                if (_useOpenRom == null) return;
                _useOpenRom.IsChecked = value;
                ShowState();
            }
        }

        private FileBox AddFile(string header, string hint, string title, string filter, bool isForSaving)
        {
            var box = new FileBox { Title = title, Filter = filter, IsForSaving = isForSaving };
            Add(new HexField { Header = header, ToolTip = hint, Content = box, Width = double.NaN, HorizontalAlignment = HorizontalAlignment.Stretch });
            return box;
        }

        private string _suggested;

        /// <summary>The patch gets the name of the project, until the user chooses another one.</summary>
        private void FollowProject()
        {
            string path = File.FullPath;
            string folder = path == null ? null : System.IO.Path.GetDirectoryName(path);
            foreach (var box in new[] { Rom, Patch, Emulator }) box.Folder = folder;
            if (folder == null || Patch.Text.Length > 0 && Patch.Text != _suggested) return;
            _suggested = System.IO.Path.GetFileNameWithoutExtension(path) + PatchFormats.All[0].Extension;
            Patch.Text = _suggested;
        }

        private static bool IsSame(string a, string b) => a != null && b != null && string.Equals(System.IO.Path.GetFullPath(a), System.IO.Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

        private void ShowState()
        {
            _problem.Visibility = Visibility.Collapsed;
            bool exists = Patch.FullPath != null && System.IO.File.Exists(Patch.FullPath);
            _patchHint.Text = Patch.FullPath == null ? "" : UsesOpenRom ? exists ? "This patch exists and will be replaced." : "This patch will be created."
                : exists ? "This patch exists, and its changes are used." : "This patch will be created without any changes.";
            _patchHint.Visibility = _patchHint.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>Returns what is missing, or null.</summary>
        public string FindProblem()
        {
            if (_isNew)
            {
                if (File.FullPath == null) return "Choose where the project file is saved, with its complete path.";
                if (!Directory.Exists(System.IO.Path.GetDirectoryName(File.FullPath))) return "The folder for the project file does not exist.";
            }
            if (Rom.FullPath == null) return "Choose the base ROM.";
            if (!System.IO.File.Exists(Rom.FullPath)) return $"The base ROM does not exist: {Rom.FullPath}";
            if (Patch.FullPath == null) return "Choose the patch.";
            if (PatchFormats.Find(Patch.FullPath) == null) return $"The patch has to be one of these files: {string.Join(", ", PatchFormats.All.Select(f => f.Extension))}";
            if (!Directory.Exists(System.IO.Path.GetDirectoryName(Patch.FullPath))) return "The folder for the patch does not exist.";
            if (IsSame(Rom.FullPath, Patch.FullPath)) return "The base ROM and the patch cannot be the same file.";
            if (Emulator.Text.Length > 0 && (Emulator.FullPath == null || !System.IO.File.Exists(Emulator.FullPath))) return $"The emulator does not exist: {Emulator.FullPath ?? Emulator.Text}";
            return null;
        }

        public void Accept()
        {
            if (_isNew && File.FullPath != null && !File.Text.EndsWith(_kind.Extension, StringComparison.OrdinalIgnoreCase)) File.Text += _kind.Extension;
            string problem = FindProblem();
            if (problem != null)
            {
                _problem.Text = problem;
                _problem.Visibility = Visibility.Visible;
                return;
            }
            if (_isNew && System.IO.File.Exists(File.FullPath) && !Dialog.Confirm(this, "Replace the project file?", $"{File.FullPath} already exists.", "Replace")) return;
            if (UsesOpenRom && System.IO.File.Exists(Patch.FullPath) && !Dialog.Confirm(this, "Replace the patch?",
                $"{Patch.FullPath} already exists. It is replaced with the changes in {System.IO.Path.GetFileName(_openRom)}.", "Replace")) return;

            if (_isNew) _project.Path = File.FullPath;
            _project.BaseRom = Rom.Text;
            _project.Patch = Patch.Text;
            _project.Emulator = Emulator.Text.Length == 0 ? null : Emulator.Text;
            _project.EmulatorArguments = Arguments.Text.Trim();
            DialogResult = true;
        }
    }
}
