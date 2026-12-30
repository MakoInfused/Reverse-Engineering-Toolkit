using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using HexTools.Core;

namespace HexTools.Wpf
{
    /// <summary>A script for the <see cref="ScriptEditor"/>: one of the entries of the library, or a part without an entry.</summary>
    public sealed class ScriptChoice
    {
        /// <summary>Shown when there is more than one, for example "User".</summary>
        public string Title { get; set; }

        /// <summary>Explains it in a tooltip.</summary>
        public string Hint { get; set; }

        /// <summary>The number in <see cref="ScriptProgram.Entries"/>, or -1 for a part.</summary>
        public int Entry { get; set; } = -1;

        /// <summary>The address of the first command, for a part.</summary>
        public int Address { get; set; } = -1;
    }

    /// <summary>A remark above a script, with a button if there is something to do about it.</summary>
    public sealed class ScriptBanner
    {
        public string Text { get; set; }
        public string Button { get; set; }

        /// <summary>The tooltip of the button.</summary>
        public string ButtonHint { get; set; }
        public Action Click { get; set; }
    }

    public enum ScriptRowKind { Command, Label, Section }

    /// <summary>A jump of a command, as it is shown in the list.</summary>
    public sealed class ScriptJumpText
    {
        public string Name { get; internal set; }
        public string Target { get; internal set; }
        internal bool HasTarget { get; set; }
        public Visibility NameVisibility => Name == null ? Visibility.Collapsed : Visibility.Visible;
        public Visibility ArrowVisibility => HasTarget ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>A row of the list in a <see cref="ScriptEditor"/>.</summary>
    public sealed class ScriptRow
    {
        public ScriptRowKind Kind { get; internal set; }
        public string Number { get; internal set; }
        public string Title { get; internal set; }
        public string Values { get; internal set; }
        public string Bytes { get; internal set; }
        public IReadOnlyList<ScriptJumpText> Jumps { get; internal set; } = new ScriptJumpText[0];
        public bool IsUnused { get; internal set; }

        /// <summary>Why the command is crossed out, for its tooltip. Null when there is nothing wrong.</summary>
        public string Problem { get; internal set; }
        public bool IsUnknown { get; internal set; }
        public ScriptLine Line { get; internal set; }
        public ScriptSection Section { get; internal set; }
        internal IReadOnlyList<Reference> References { get; set; } = new Reference[0];
        public string ReferencesText => $"References ×{References.Count}";
        public Visibility ReferencesVisibility => References.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        internal bool IsOpen { get; set; }
        internal bool CanToggle { get; set; }
        public string ToggleText => IsOpen ? "Hide" : "Show commands";
        public Visibility ToggleVisibility => CanToggle ? Visibility.Visible : Visibility.Collapsed;
        public override string ToString() => Title;
    }

    /// <summary>
    /// Shows the scripts of a <see cref="ScriptLibrary"/> as a list of commands, and edits them. The commands and their arguments come
    /// from the format of the library, so this works for any game whose scripts can be described like that.
    /// </summary>
    public class ScriptEditor : UserControl
    {
        private static RoutedUICommand Command(string text, string name, Key key = Key.None, ModifierKeys modifiers = ModifierKeys.None)
        {
            var command = new RoutedUICommand(text, name, typeof(ScriptEditor));
            if (key != Key.None) command.InputGestures.Add(new KeyGesture(key, modifiers));
            return command;
        }

        public static readonly RoutedUICommand InsertAbove = Command("Insert above…", nameof(InsertAbove), Key.Insert, ModifierKeys.Shift);
        public static readonly RoutedUICommand InsertBelow = Command("Insert below…", nameof(InsertBelow), Key.Insert);
        public static readonly RoutedUICommand ReplaceCommand = Command("Replace with…", nameof(ReplaceCommand));
        public static readonly RoutedUICommand Duplicate = Command("Duplicate", nameof(Duplicate), Key.D, ModifierKeys.Control);
        public static readonly RoutedUICommand MoveUp = Command("Move up", nameof(MoveUp), Key.Up, ModifierKeys.Alt);
        public static readonly RoutedUICommand MoveDown = Command("Move down", nameof(MoveDown), Key.Down, ModifierKeys.Alt);
        public static readonly RoutedUICommand JumpToTarget = Command("Jump to target", nameof(JumpToTarget), Key.Enter, ModifierKeys.Control);
        public static readonly RoutedUICommand JumpBack = Command("Jump back", nameof(JumpBack), Key.Left, ModifierKeys.Alt);
        public static readonly RoutedUICommand NamePlace = Command("Name this place…", nameof(NamePlace), Key.F2);
        public static readonly RoutedUICommand ToggleSection = Command("Show commands", nameof(ToggleSection));
        public static readonly RoutedUICommand OpenSection = Command("Open", nameof(OpenSection));
        public static readonly RoutedUICommand CopySection = Command("Make own copy", nameof(CopySection));

        public static readonly RoutedUICommand ShowReferences = Command("References", nameof(ShowReferences));

        // Shared parts with more commands than this are closed at first.
        private const int LongSection = 12;

        private const double NarrowList = 520;

        // Cut and copied commands, for all editors of the program.
        private static List<ScriptLine> _clipboard;
        private static ScriptProgram _clipboardProgram;

        private readonly StackPanel _views = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 14, 0) };
        private readonly StackPanel _tools = new StackPanel { Orientation = Orientation.Horizontal };
        private readonly StackPanel _modes = new StackPanel { Orientation = Orientation.Horizontal };
        private readonly StackPanel _banners = new StackPanel();
        private readonly ListBox _list = new ListBox { SelectionMode = SelectionMode.Extended, FocusVisualStyle = null };
        private readonly StackPanel _details = new StackPanel();
        private readonly TextBlock _place = new TextBlock(), _space = new TextBlock();
        private readonly TextBox _bytes = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalContentAlignment = VerticalAlignment.Top };
        private readonly Grid _commandsView = new Grid();
        private readonly DockPanel _bytesView = new DockPanel { Visibility = Visibility.Collapsed };
        private readonly HashSet<ScriptHome> _toggled = new HashSet<ScriptHome>();
        private readonly Stack<int> _back = new Stack<int>();
        private IReadOnlyList<ScriptChoice> _choices = new ScriptChoice[0];
        private int _choice;
        private string _owner = "";
        private ScriptProgram _program;
        private List<ScriptSection> _sections = new List<ScriptSection>();
        private Dictionary<ScriptLine, string> _places = new Dictionary<ScriptLine, string>();
        private bool _loading;

        public ScriptEditor()
        {
            var add = new Button { Content = "Add command", ToolTip = "Adds a command below the selected one (Ins)", Command = InsertBelow, Margin = new Thickness(0, 0, 8, 0) };
            add.SetResourceReference(StyleProperty, "Hex.AccentButton");
            _tools.Children.Add(add);
            AddTool("Icon.Copy", Duplicate, "Duplicate (Ctrl+D)");
            AddTool("Icon.Delete", ApplicationCommands.Delete, "Delete (Del)");
            AddTool("Icon.Up", MoveUp, "Move up (Alt+Up)");
            AddTool("Icon.Down", MoveDown, "Move down (Alt+Down)");
            AddSegment(_modes, "Commands", true, () => ShowBytes(false), "Shows what every command does");
            AddSegment(_modes, "Bytes", false, () => ShowBytes(true), "Shows the script as it is in the ROM. It can be changed as text there.");

            var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 12), LastChildFill = false };
            bar.Children.Add(_views);
            bar.Children.Add(_tools);
            DockPanel.SetDock(_modes, Dock.Right);
            bar.Children.Add(_modes);

            _place.SetResourceReference(TextBlock.ForegroundProperty, "Hex.TextMuted");
            _space.SetResourceReference(TextBlock.ForegroundProperty, "Hex.TextMuted");
            _place.TextTrimming = TextTrimming.CharacterEllipsis;
            var foot = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
            DockPanel.SetDock(_space, Dock.Right);
            foot.Children.Add(_space);
            foot.Children.Add(_place);

            _list.SetResourceReference(ItemsControl.ItemTemplateProperty, "Hex.ScriptRow");
            _list.SetResourceReference(ItemsControl.ItemContainerStyleProperty, "Hex.ScriptItem");
            ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
            TextSearch.SetTextPath(_list, nameof(ScriptRow.Title));
            _list.SelectionChanged += OnSelectionChanged;
            _list.ContextMenu = CreateMenu();
            AddDragging();
            // The bytes are also in the details, so they leave their space to the values when there is not much.
            _list.SizeChanged += (s, e) => _list.Tag = e.NewSize.Width < NarrowList ? "Narrow" : null;
            _commandsView.ColumnDefinitions.Add(new ColumnDefinition { MinWidth = 260 });
            _commandsView.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
            _commandsView.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.45, GridUnitType.Star), MinWidth = 250, MaxWidth = 400 });
            var frame = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Child = _list };
            frame.SetResourceReference(Border.BackgroundProperty, "Hex.Background");
            frame.SetResourceReference(Border.BorderBrushProperty, "Hex.Border");
            _commandsView.Children.Add(frame);
            var scroll = new ScrollViewer { Content = _details, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
            Grid.SetColumn(scroll, 2);
            _commandsView.Children.Add(scroll);

            _bytes.FontFamily = new System.Windows.Media.FontFamily("Consolas");
            var apply = new Button { Content = "Apply", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) };
            apply.Click += (s, e) => ApplyBytes();
            DockPanel.SetDock(apply, Dock.Bottom);
            var hint = CreateHint("One command per line. Spaces and line breaks don't matter, but the bytes have to be complete commands. Only the script's own commands are here, not the shared parts.");
            hint.Margin = new Thickness(0, 0, 0, 10);
            DockPanel.SetDock(hint, Dock.Top);
            _bytesView.Children.Add(apply);
            _bytesView.Children.Add(hint);
            _bytesView.Children.Add(_bytes);

            var layout = new DockPanel();
            DockPanel.SetDock(bar, Dock.Top);
            DockPanel.SetDock(_banners, Dock.Top);
            DockPanel.SetDock(foot, Dock.Bottom);
            layout.Children.Add(_banners);
            layout.Children.Add(bar);
            layout.Children.Add(foot);
            layout.Children.Add(new Grid { Children = { _commandsView, _bytesView } });
            Content = layout;
            Bind();
        }

        /// <summary>The scripts of the ROM. Has to be set before anything can be shown.</summary>
        public IScriptLibrary Library { get; set; }

        /// <summary>Names a script for the user.</summary>
        public Func<ScriptEntry, string> NameEntry { get; set; } = entry => entry.ToString();

        /// <summary>Goes to the place where a script or part can be edited by itself. Without it there is no button for that.</summary>
        public Action<ScriptHome> OpenHome { get; set; }

        /// <summary>
        /// Goes to a script of a list of references. Gets the address of the command which is used, for <see cref="ShowEntry"/>. Without it the references are only names.
        /// </summary>
        public Action<ScriptEntry, int> OpenEntry { get; set; }

        /// <summary>What the user can do when there is no space, as a sentence.</summary>
        public Func<string> SpaceAdvice { get; set; } = () => "";

        /// <summary>
        /// Supplies what can be chosen for an argument whose format names a list of values. Gets the script, the command, the argument and the view, or -1 for the usual one.
        /// Without it, or when it returns null, the list of the format is shown.
        /// </summary>
        public Func<ScriptEntry, ScriptLine, ScriptArgumentFormat, int, PickerList> FindValues { get; set; }

        /// <summary>Something to tell about a script above its commands, or null.</summary>
        public Func<ScriptEntry, ScriptBanner> Banner { get; set; }

        /// <summary>The name of the scripts in the history.</summary>
        public string ChangeName { get; set; } = "Script";

        /// <summary>The selected commands.</summary>
        public IReadOnlyList<ScriptLine> SelectedLines => _list.SelectedItems.OfType<ScriptRow>().Where(r => r.Line != null).OrderBy(r => _list.Items.IndexOf(r)).Select(r => r.Line).ToList();
        public IReadOnlyList<ScriptRow> Rows => _list.Items.OfType<ScriptRow>().ToList();

        #region Showing

        /// <param name="owner">What the scripts belong to, for the history.</param>
        public void Show(string owner, params ScriptChoice[] choices)
        {
            bool isSame = _owner == owner && _choices.Count == choices.Length && _choices.Zip(choices, (a, b) => a.Entry == b.Entry && (a.Entry >= 0 || a.Address == b.Address)).All(x => x);
            _owner = owner;
            _choices = choices;
            if (_choice >= choices.Length) _choice = 0;
            if (!isSame)
            {
                _back.Clear();
                _toggled.Clear();
                _views.Children.Clear();
                _views.Visibility = choices.Length > 1 ? Visibility.Visible : Visibility.Collapsed;
                for (int i = 0; i < choices.Length && choices.Length > 1; i++)
                {
                    int number = i;
                    AddSegment(_views, choices[i].Title, i == _choice, () =>
                    {
                        _choice = number;
                        _back.Clear();
                        Refresh();
                    }, choices[i].Hint);
                }
            }
            Refresh(isSame ? SelectedLines.FirstOrDefault()?.Address ?? -1 : -1);
        }

        /// <summary>Shows the scripts as they are in the ROM now.</summary>
        /// <param name="address">The command to select.</param>
        public void Refresh(int address = -1)
        {
            if (Library == null || FieldHost.InDesigner(this)) return;
            var before = _program;
            _program = Library.Program;
            if (_program != before) FollowToggled();
            var home = CurrentHome;
            _modes.Visibility = Library.HasBytes ? Visibility.Visible : Visibility.Collapsed;
            _sections = home == null ? new List<ScriptSection>() : _program.FindSections(home);
            NamePlaces();
            _loading = true;
            var rows = CreateRows();
            _list.ItemsSource = rows;
            var selected = rows.FirstOrDefault(r => r.Line != null && r.Line.Address == address) ?? rows.FirstOrDefault(r => r.Line != null);
            _list.SelectedItem = selected;
            if (selected != null) _list.ScrollIntoView(address < 0 ? rows[0] : selected);
            _loading = false;
            ShowBanners(home);
            ShowDetails();
            ShowPlace(home);
            _bytes.Text = home == null ? "" : string.Join("\r\n", OwnLines(home).Select(l => FormatBytes(l.Bytes)));
            CommandManager.InvalidateRequerySuggested();
        }

        private ScriptEntry CurrentEntry => _choice < _choices.Count && _choices[_choice].Entry is int entry && entry >= 0 && _program != null && entry < _program.Entries.Count ? _program.Entries[entry] : null;
        private ScriptHome CurrentHome => _program == null || _choice >= _choices.Count ? null : _choices[_choice].Entry >= 0 ? CurrentEntry?.Start?.Home : _program.At(_choices[_choice].Address)?.Home;
        /// <summary>False when no commands can be added or removed here.</summary>
        private bool CanChange => CurrentHome is ScriptHome home && Library.CanChange(home);
        private IEnumerable<ScriptLine> OwnLines(ScriptHome home) => _program.Lines.Where(l => l.Home == home && l.Command != null);

        private IEnumerable<string> NamesOf(ScriptHome home) => home.IsPrivate ? _program.FindUsers(home.Start)[0].Entries.Select(NameEntry).Distinct() : home.IsPart ? new[] { home.Name } : home.Entries.Select(NameEntry).Distinct();

        /// <summary>A short name. Some scripts belong to a lot of entries.</summary>
        private string NameHome(ScriptHome home)
        {
            var names = NamesOf(home).ToList();
            return names.Count <= 3 ? string.Join(", ", names) : $"{names[0]}, {names[1]} and {names.Count - 2} more";
        }

        private void FollowToggled()
        {
            var starts = _toggled.Select(h => h.Start.Address).ToList();
            _toggled.Clear();
            if (_program == null) return;
            foreach (var home in _program.Homes.Where(h => starts.Contains(h.Start.Address))) _toggled.Add(home);
        }

        private bool IsOpen(ScriptSection section) => section.IsOwn || section.Lines.Count <= LongSection != _toggled.Contains(section.Home);

        private void NamePlaces()
        {
            _places = new Dictionary<ScriptLine, string>();
            var lines = _sections.SelectMany(s => s.Lines).ToList();
            var targets = new HashSet<ScriptLine>(lines.SelectMany(l => l.Targets).Select(t => t.Value));
            int number = 1;
            foreach (var line in lines.Where(l => l.Name != null || targets.Contains(l))) _places.Add(line, line.Name ?? $"Place {number++}");
        }

        private List<ScriptRow> CreateRows()
        {
            var rows = new List<ScriptRow>();
            int number = 1;
            foreach (var section in _sections)
            {
                bool isOpen = IsOpen(section);
                if (!section.IsOwn)
                    rows.Add(new ScriptRow
                    {
                        Kind = ScriptRowKind.Section,
                        Section = section,
                        Title = section.FirstNumber == 1 ? NameHome(section.Home) : $"{NameHome(section.Home)}, from command {section.FirstNumber}",
                        Values = string.Join(". ", new[] { isOpen ? null : $"{section.Lines.Count} commands", FindReferences(section.Lines[0]).Count == 0 ? "Not used by other scripts" : null }.Where(t => t != null)),
                        References = FindReferences(section.Lines[0]),
                        IsOpen = isOpen,
                        CanToggle = section.Lines.Count > 1
                    });
                foreach (var line in section.Lines)
                {
                    int current = number++;
                    if (!isOpen) continue;
                    if (_places.TryGetValue(line, out string place)) rows.Add(new ScriptRow { Kind = ScriptRowKind.Label, Title = place });
                    var jumps = line.Arguments.Where(a => a.IsJump).ToList();
                    rows.Add(new ScriptRow
                    {
                        Kind = ScriptRowKind.Command,
                        Line = line,
                        Section = section,
                        Number = current.ToString(CultureInfo.CurrentCulture),
                        Title = line.Command.Name,
                        Values = Describe(line),
                        Bytes = Library.DescribeShort(line),
                        IsUnused = line.IsUnused,
                        Problem = line.IsUnused ? ExplainUnused(line) : null,
                        IsUnknown = line.Command.IsUnknown,
                        Jumps = jumps.Select(a => new ScriptJumpText { Name = jumps.Count > 1 ? a.Name : null, HasTarget = line.GetTarget(a) != null, Target = NameTarget(line, a) }).ToList()
                    });
                }
            }
            // What has no values would only take space.
            foreach (var row in rows.Where(r => string.IsNullOrEmpty(r.Values))) row.Values = null;
            return rows;
        }

        /// <summary>Why nothing leads to a command: the last one before it which runs does not go on to the next one.</summary>
        private string ExplainUnused(ScriptLine line)
        {
            var lines = _sections.SelectMany(s => s.Lines).ToList();
            int place = lines.IndexOf(line);
            var cause = lines.Take(Math.Max(0, place)).LastOrDefault(l => !l.IsUnused);
            if (cause == null) return "This command never runs, because nothing leads to it.";
            string name = $"“{cause.Command.Name}” (command {lines.IndexOf(cause) + 1})";
            return cause.Targets.Any()
                ? $"This command never runs: {name} always goes somewhere else, and nothing jumps here. Move this one in front of it, or delete it."
                : $"This command never runs: {name} ends the script, and nothing jumps here. Move this one in front of it, or delete it.";
        }

        /// <summary>The other scripts which run one of these commands.</summary>
        private IReadOnlyList<Reference> FindReferences(params ScriptLine[] lines) => CreateReferences(lines, CurrentEntry, false);

        /// <param name="withCurrent">Whether the script which is shown is in the list as well.</param>
        private IReadOnlyList<Reference> CreateReferences(IEnumerable<ScriptLine> lines, ScriptEntry current, bool withCurrent)
        {
            var found = new Dictionary<ScriptEntry, ScriptLine>();
            foreach (var line in lines)
                foreach (var entry in _program.FindUsers(line).SelectMany(h => h.Entries))
                    if (!found.ContainsKey(entry)) found.Add(entry, line);
            return found.Where(f => withCurrent || f.Key != current).Select(f => new Reference
            {
                Name = NameEntry(f.Key),
                Open = OpenEntry == null || f.Key == current ? (Action)null : () => OpenEntry(f.Key, f.Value.Address)
            }).OrderBy(r => r.Name, StringComparer.CurrentCulture).ToList();
        }

        /// <summary>Shows one of the scripts which can be chosen here, and selects a command of it.</summary>
        /// <returns>False when it is not one of them.</returns>
        public bool ShowEntry(int entry, int address)
        {
            int choice = _choices.ToList().FindIndex(c => c.Entry == entry);
            if (choice < 0) return false;
            if (choice != _choice && choice < _views.Children.Count) ((RadioButton)_views.Children[choice]).IsChecked = true;
            if (_program?.At(address) is ScriptLine line) Reveal(line);
            return true;
        }

        private static string FormatBytes(byte[] bytes) => HexConvert.ToHexString(bytes, " ");

        private string NameTarget(ScriptLine line, ScriptArgumentFormat argument)
        {
            var target = line.GetTarget(argument);
            if (target == null) return argument.NoJumpName ?? $"Value {line.Get(argument)}";
            if (_places.TryGetValue(target, out string place) && _sections.FirstOrDefault(s => s.Lines.Contains(target)) is ScriptSection section)
                return IsOpen(section) ? place : NameHome(section.Home);
            return NameHome(target.Home);
        }

        private static string FormatNumber(ScriptArgumentFormat argument, long value)
        {
            string text = argument.IsHex ? value.ToString("X" + Math.Max(1, (argument.LargestNumber.ToString("X").Length)), CultureInfo.InvariantCulture) : argument.ToNumber(value).ToString(CultureInfo.CurrentCulture);
            return string.IsNullOrEmpty(argument.Unit) ? text : $"{text} {argument.Unit}";
        }

        private static string Describe(ScriptLine line)
        {
            var values = line.Arguments.Where(a => !a.IsJump).ToList();
            var parts = new List<string>();
            foreach (var argument in values)
            {
                long value = line.Get(argument);
                if (argument.Usual != null && argument.Type != ScriptArgumentType.Check && argument.ToNumber(value) == argument.Usual) continue;
                switch (argument.Type)
                {
                    case ScriptArgumentType.Check:
                        if (value != 0) parts.Add(parts.Count == 0 ? argument.Name : char.ToLower(argument.Name[0], CultureInfo.CurrentCulture) + argument.Name.Substring(1));
                        break;
                    case ScriptArgumentType.List:
                        var items = DefinitionCatalog.Find(argument.ItemSource)?.Items;
                        parts.Add(items != null && value < items.Count ? items[(int)value].Name : value.ToString("X2", CultureInfo.InvariantCulture));
                        break;
                    default:
                        string choice = argument.FindChoice(value), text = choice ?? FormatNumber(argument, value);
                        parts.Add(choice == null && values.Count > 1 && argument.Type == ScriptArgumentType.Number && string.IsNullOrEmpty(argument.Unit) ? $"{argument.Name.ToLowerInvariant()} {text}" : text);
                        break;
                }
            }
            if (parts.Count == 0 && values.Count > 0) return "None";
            string result = string.Join(", ", parts);
            return result.Length > 0 ? char.ToUpper(result[0], CultureInfo.CurrentCulture) + result.Substring(1) : result;
        }

        private void ShowBanners(ScriptHome home)
        {
            _banners.Children.Clear();
            if (_program == null || home == null)
            {
                AddBanner("There is no script which could be read here.", null, null);
                return;
            }
            if (!_program.IsComplete)
                AddBanner("Some scripts of this ROM could not be read, probably because of a patch. Values can be changed, but no commands can be added or removed. " + _program.Problems[0], null, null);
            if (Banner?.Invoke(CurrentEntry) is ScriptBanner banner) AddBanner(banner.Text, banner.Button, banner.Click, null, banner.ButtonHint);
            if (!_program.IsComplete || !Library.CanChange(home)) return;
            if (home.Entries.Count > 1 && CurrentEntry != null)
                AddBanner("Shared script. A change applies to all scripts which use it.", "Make own copy", () => MakeOwnCopy(home), FindReferences(OwnLines(home).ToArray()), CopyHint);
            else if (CurrentEntry != null && OwnLines(home).Any(l => _program.FindUsers(l).Count > 1))
            {
                var lines = OwnLines(home).ToList();
                int first = lines.FindIndex(l => _program.FindUsers(l).Count > 1);
                AddBanner(first == 0 ? "Other scripts use this one as well. A change applies to all of them." : $"Other scripts use a part of this one, starting at command {first + 1}. A change there applies to them as well.", "Make own copy", () => MakeOwnCopy(home), FindReferences(lines.ToArray()), CopyHint);
            }
            foreach (string signal in FindMissingSignals())
                AddBanner($"This script waits for signal {signal}, but the other one never sends it. The game would stop there.", null, null);
        }

        private IEnumerable<string> FindMissingSignals()
        {
            if (_choices.Count != 2 || _choices.Any(c => c.Entry < 0)) yield break;
            IEnumerable<string> Find(int choice, string kind) => (_program.Entries[_choices[choice].Entry].Start?.Home is ScriptHome home ? _program.FindSections(home).SelectMany(s => s.Lines) : new ScriptLine[0])
                .Where(l => l.Command.Signal == kind && !l.IsUnused && (kind == "Send" || l.Get(l.Command.Arguments[0]) != Library.Format.FirstSignal)).Select(l => FormatNumber(l.Command.Arguments[0], l.Get(l.Command.Arguments[0]))).Distinct();
            var sent = Find(1 - _choice, "Send").Concat(Find(_choice, "Send")).ToList();
            foreach (string signal in Find(_choice, "Wait").Where(s => !sent.Contains(s))) yield return signal;
        }

        private void AddBanner(string text, string button, Action click, IReadOnlyList<Reference> references = null, string hint = null)
        {
            var row = new DockPanel();
            if (button != null)
            {
                var control = new Button { Content = button, ToolTip = hint, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
                control.Click += (s, e) => click();
                DockPanel.SetDock(control, Dock.Right);
                row.Children.Add(control);
            }
            if (references?.Count > 0)
            {
                var link = ReferenceList.CreateLink("These scripts use it as well. Click one to go there.", references);
                link.Margin = new Thickness(14, 0, 0, 0);
                DockPanel.SetDock(link, Dock.Right);
                row.Children.Add(link);
            }
            row.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, MaxHeight = 54, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = text });
            var border = new Border { Child = row, CornerRadius = new CornerRadius(6), Padding = new Thickness(14, 9, 10, 9), Margin = new Thickness(0, 0, 0, 12) };
            border.SetResourceReference(Border.BackgroundProperty, "Hex.Input");
            _banners.Children.Add(border);
        }

        private void ShowPlace(ScriptHome home)
        {
            _place.Text = home == null ? "" : Library.DescribePlace(home);
            _space.Text = home == null ? "" : Library.DescribeSpace(home);
        }

        #endregion

        #region Details

        private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            e.Handled = true;
            if (_loading) return;
            foreach (var row in _list.SelectedItems.OfType<ScriptRow>().Where(r => r.Line == null).ToList()) _list.SelectedItems.Remove(row);
            ShowDetails();
        }

        private static TextBlock CreateHint(string text)
        {
            var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
            block.SetResourceReference(StyleProperty, "Hex.Hint");
            return block;
        }

        private const string DefaultHint = "A value of the selected command. Changes are written at once and can be undone.",
            CopyHint = "Copies the commands, so that a change only applies to this script";

        private void AddDetail(string label, FrameworkElement content, string hint = null)
        {
            var field = new HexField { Header = label, Content = content, ToolTip = hint ?? content.ToolTip ?? DefaultHint, Width = double.NaN, HorizontalAlignment = HorizontalAlignment.Stretch };
            _details.Children.Add(field);
            if (hint == null) return;
            field.Margin = new Thickness(field.Margin.Left, field.Margin.Top, field.Margin.Right, 2);
            var text = CreateHint(hint);
            text.Margin = new Thickness(0, 0, 0, 14);
            _details.Children.Add(text);
        }

        private void ShowDetails()
        {
            _details.Children.Clear();
            var lines = SelectedLines;
            if (lines.Count != 1)
            {
                if (lines.Count > 1) _details.Children.Add(CreateHint($"{lines.Count} commands are selected. They can be moved, copied, duplicated or deleted together."));
                return;
            }
            var line = lines[0];
            var commands = Library.Format.Commands.OrderBy(c => c.IsUnknown).ThenBy(c => c.Name, StringComparer.CurrentCulture).ToList();
            if (!commands.Contains(line.Command)) commands.Add(line.Command);
            var box = new ChoiceBox { ItemsSource = commands, SelectedItem = line.Command, IsEnabled = CanChange };
            box.SelectionChanged += (s, e) =>
            {
                if (box.SelectedItem is ScriptCommandFormat command && command != line.Command) Replace(line, command);
            };
            AddDetail("Command", box, line.Command.IsUnknown ? "It is not known yet what this command does. It can be moved, copied and deleted like the others." : line.Command.Description);
            foreach (var argument in line.Arguments.ToList())
            {
                if (argument.Type == ScriptArgumentType.Check)
                {
                    var check = new CheckBox { Content = argument.Name, IsChecked = line.Get(argument) != 0, ToolTip = argument.Description, Margin = new Thickness(0, 0, 0, 10) };
                    check.Click += (s, e) => SetValue(line, argument, check.IsChecked == true ? 1 : 0);
                    _details.Children.Add(check);
                }
                else AddDetail(argument.Name, argument.IsJump ? CreateJumpBox(line, argument) : argument.Type == ScriptArgumentType.Number ? CreateNumberBox(line, argument) : CreateChoiceBox(line, argument),
                    CreateArgumentHint(line, argument));
            }
            var place = Library.DescribeLine(line);
            AddDetail(Library.HasBytes ? "Bytes" : "Place", new TextBlock { Text = place.Item1, FontFamily = new System.Windows.Media.FontFamily("Consolas"), TextWrapping = TextWrapping.Wrap }, place.Item2);
            if (line.IsUnused) _details.Children.Add(CreateHint(ExplainUnused(line)));
            var references = FindReferences(line);
            if (references.Count > 0) AddDetail("Other scripts with this command", ReferenceList.CreateLink("These scripts run this command as well, so a change applies to them too. Click one to go there.", references));
        }

        private static string CreateArgumentHint(ScriptLine line, ScriptArgumentFormat argument)
        {
            long value = line.Get(argument);
            string name = argument.Type == ScriptArgumentType.Number ? argument.FindChoice(value) : null;
            var parts = new[] { name == null ? null : name + ".", argument.FindValue(value)?.Description, argument.Description }.Where(t => !string.IsNullOrEmpty(t)).ToList();
            return parts.Count == 0 ? null : string.Join(" ", parts);
        }

        private FrameworkElement CreateNumberBox(ScriptLine line, ScriptArgumentFormat argument)
        {
            var box = new NumberBox
            {
                HexDigits = argument.IsHex ? argument.LargestNumber.ToString("X").Length : 0,
                Minimum = argument.Minimum ?? (argument.Signed ? -(argument.LargestNumber + 1) / 2 : 0),
                Maximum = argument.Maximum ?? (argument.Signed ? argument.LargestNumber / 2 : argument.LargestNumber),
                Value = argument.ToNumber(line.Get(argument)),
                Width = 130,
                HorizontalAlignment = HorizontalAlignment.Left
            };
            box.ValueEntered += (s, e) => SetValue(line, argument, argument.ToBits(box.Value));
            if (argument.Values != null) return AddPicker(line, argument, box);
            if (string.IsNullOrEmpty(argument.Unit)) return box;
            var unit = new TextBlock { Text = argument.Unit, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
            unit.SetResourceReference(TextBlock.ForegroundProperty, "Hex.TextMuted");
            return new StackPanel { Orientation = Orientation.Horizontal, Children = { box, unit } };
        }

        private PickerList LoadValues(ScriptLine line, ScriptArgumentFormat argument, int view) => FindValues?.Invoke(CurrentEntry, line, argument, view)
            ?? new PickerList { Items = Library.Format.Values[argument.Values].Select(v => new PickerItem { Number = v.Number, Name = v.Name, Description = v.Description }).ToList() };

        /// <summary>The scripts which have this number in an argument with the same list.</summary>
        private IReadOnlyList<Reference> FindUsersOf(string list, long number) =>
            CreateReferences(_program.Lines.Where(l => l.Command != null && l.Arguments.Any(a => a.Values == list && l.Get(a) == number)), CurrentEntry, true);

        private FrameworkElement AddPicker(ScriptLine line, ScriptArgumentFormat argument, FrameworkElement box)
        {
            long value = line.Get(argument);
            var button = new Button { Content = "Choose…", Margin = new Thickness(10, 0, 0, 0) };
            button.Click += (s, e) =>
            {
                Action leave = null;
                long? chosen = ItemPicker.Ask(this, argument.Name, view => LoadValues(line, argument, view), value, number => FormatNumber(argument, number), number => FindUsersOf(argument.Values, number), action => leave = action);
                if (leave != null) leave();
                else if (chosen != null && chosen != value) SetValue(line, argument, chosen.Value);
                // The picture can be for another view now.
                else ShowDetails();
            };
            var panel = new StackPanel { Children = { new StackPanel { Orientation = Orientation.Horizontal, Children = { box, button } } } };
            var values = LoadValues(line, argument, -1);
            var item = values.Items.FirstOrDefault(i => i.Number == value);
            if (item?.Picture?.Invoke() is System.Windows.Media.ImageSource picture)
            {
                var image = ItemPicker.CreatePicture(picture, Math.Max(96, Math.Min(240, picture.Width)));
                image.HorizontalAlignment = HorizontalAlignment.Left;
                image.Margin = new Thickness(0, 10, 0, 0);
                panel.Children.Add(image);
                if (values.View >= 0 && values.View < values.Views.Count) panel.Children.Add(CreateHint(values.Views[values.View]));
            }
            // Texts which only the program knows. The names in the format are shown below anyway.
            else if (item != null && argument.FindValue(value) == null && !string.IsNullOrEmpty(item.Name)) panel.Children.Add(CreateHint(item.Name));
            return panel;
        }

        private FrameworkElement CreateChoiceBox(ScriptLine line, ScriptArgumentFormat argument)
        {
            long value = line.Get(argument);
            var items = argument.Type == ScriptArgumentType.List
                ? Choices.Create(argument.ItemSource, AddressFormat.Index, 2, null).Where(i => i.Key <= argument.LargestNumber).ToList()
                : argument.AllChoices.Select(c => new ChoiceItem(c.Key, c.Value, 2)).ToList();
            var selected = items.FirstOrDefault(i => i.Key == value);
            if (selected == null) items.Add(selected = new ChoiceItem(value, "(not in the list)", 2));
            var box = new ChoiceBox { ItemsSource = items, SelectedItem = selected };
            box.SelectionChanged += (s, e) =>
            {
                if (box.SelectedItem is ChoiceItem item && item.Key != value) SetValue(line, argument, item.Key);
            };
            if (argument.Type != ScriptArgumentType.List) return box;
            box.HasPicker = true;
            box.PickerTitle = argument.Name;
            if (ItemPictures.Draw(selected) == null) return box;
            return new StackPanel { Children = { box, new ItemPicture { Source = box, Width = 96, Height = 96, Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left } } };
        }

        private sealed class Target
        {
            public string Name;
            public ScriptLine Line;
            public override string ToString() => Name;
        }

        private FrameworkElement CreateJumpBox(ScriptLine line, ScriptArgumentFormat argument)
        {
            var items = new List<Target>();
            if (argument.NoJump != null) items.Add(new Target { Name = argument.NoJumpName ?? "No jump" });
            int number = 1;
            foreach (var other in _sections.SelectMany(s => s.Lines))
            {
                string text = Describe(other);
                items.Add(new Target
                {
                    Line = other,
                    Name = $"{number++}: {other.Command.Name}{(text.Length > 0 ? $" ({text})" : "")}{(_places.TryGetValue(other, out string place) ? $" – {place}" : "")}"
                });
            }
            var target = line.GetTarget(argument);
            var selected = items.FirstOrDefault(i => i.Line == target);
            if (selected == null) items.Add(selected = new Target { Line = target, Name = NameHome(target.Home) });
            var box = new ChoiceBox { ItemsSource = items, SelectedItem = selected, IsEnabled = CanChange || Library.HasBytes };
            box.SelectionChanged += (s, e) =>
            {
                if (!(box.SelectedItem is Target item) || item.Line == target) return;
                Run($"{line.Command.Name}: {argument.Name}", program =>
                {
                    line.SetTarget(argument, item.Line);
                    return line;
                });
            };
            return box;
        }

        private void SetValue(ScriptLine line, ScriptArgumentFormat argument, long value)
        {
            if (!ConfirmShared(line) || !ConfirmSharers(line))
            {
                // The control still shows the new value.
                Dispatcher.BeginInvoke(new Action(() => Refresh(line.Address)));
                return;
            }
            Run($"{line.Command.Name}: {argument.Name}", program =>
            {
                line.Set(argument, value);
                return line;
            });
        }

        #endregion

        #region Editing

        /// <summary>Makes an edit as one undo step, and shows what came out of it.</summary>
        /// <param name="edit">Returns the command to select.</param>
        private bool Run(string name, Func<ScriptProgram, ScriptLine> edit)
        {
            var before = SelectedLines.FirstOrDefault()?.Address ?? -1;
            if (Library.Program != _program)
            {
                Refresh(before);
                return false;
            }
            ScriptLine selected = null;
            var part = CurrentEntry == null ? CurrentHome : null;
            string problem = null;
            try
            {
                Library.Edit(new ChangeSource($"{ChangeName}, {name}", _owner), program => selected = edit(program));
                // A part is only known by its first command.
                if (part != null) _choices[_choice].Address = part.Start.Address;
            }
            catch (ScriptSpaceException ex)
            {
                problem = $"{ex.Message} {SpaceAdvice()}";
            }
            catch (InvalidOperationException ex)
            {
                problem = ex.Message;
            }
            Refresh(problem == null ? selected?.Address ?? before : before);
            if (problem != null) Dialog.Error(this, "This change is not possible", problem);
            return problem == null;
        }

        private ScriptLine NextOf(ScriptProgram program, ScriptLine line)
        {
            var lines = program.Lines;
            for (int i = 0; i + 1 < lines.Count; i++)
                if (lines[i] == line) return lines[i + 1].Command != null && lines[i + 1].Home == line.Home ? lines[i + 1] : line;
            return line;
        }

        /// <summary>Adds a command next to the selected ones.</summary>
        public void Insert(ScriptCommandFormat command, bool behind)
        {
            var lines = SelectedLines;
            if (lines.Count == 0 || !ConfirmShared(lines[0])) return;
            var other = behind ? lines[lines.Count - 1] : lines[0];
            Run($"Add {command.Name}", program =>
            {
                var line = program.Create(command, behind ? NextOf(program, other) : other);
                program.Insert(other, behind, line);
                return line;
            });
        }

        private void AskInsert(bool behind)
        {
            var command = AskCommand("Add a command");
            if (command != null) Insert(command, behind);
        }

        public void Replace(ScriptLine line, ScriptCommandFormat command)
        {
            Run($"Replace {line.Command.Name}", program =>
            {
                var other = program.Create(command, line.Targets.Select(t => t.Value).FirstOrDefault() ?? NextOf(program, line));
                // Values with the same name are most likely meant for both.
                foreach (var argument in other.Arguments.Where(a => !a.IsJump).ToList())
                    if (line.Arguments.FirstOrDefault(a => a.Name == argument.Name && a.Type == argument.Type) is ScriptArgumentFormat same && line.Get(same) <= argument.LargestNumber) other.Set(argument, line.Get(same));
                program.Replace(line, other);
                // Without a jump in the old command, the new one goes on behind itself.
                foreach (var target in other.Targets.Where(t => t.Value == line).ToList()) other.SetTarget(target.Key, NextOf(program, other));
                return other;
            });
        }

        public void DeleteSelected()
        {
            var lines = SelectedLines;
            if (lines.Count == 0 || !ConfirmShared(lines[0])) return;
            int links = _program.CountLinks(lines.ToList());
            if (links > 0 && !Dialog.Confirm(this, lines.Count == 1 ? "Delete this command?" : $"Delete {lines.Count} commands?",
                $"{links} other command(s) jump here. They will go to the command behind it instead.", "Delete")) return;
            var after = _sections.SelectMany(s => s.Lines).SkipWhile(l => l != lines[lines.Count - 1]).Skip(1).FirstOrDefault() ?? _sections.SelectMany(s => s.Lines).TakeWhile(l => l != lines[0]).LastOrDefault();
            Run(lines.Count == 1 ? $"Delete {lines[0].Command.Name}" : $"Delete {lines.Count} commands", program =>
            {
                program.Remove(lines.ToList());
                return after;
            });
        }

        public void MoveSelected(int direction)
        {
            var lines = SelectedLines;
            if (lines.Count == 0) return;
            bool moved = false;
            var addresses = new List<ScriptLine>(lines);
            Run(lines.Count == 1 ? $"Move {lines[0].Command.Name}" : $"Move {lines.Count} commands", program =>
            {
                moved = program.Move(lines, direction);
                return lines[0];
            });
            if (moved) Select(addresses.Select(l => l.Address));
        }

        #region Dragging

        private Point? _dragStart;
        private bool _keepsSelection;
        private DropLine _dropLine;

        private void AddDragging()
        {
            _list.AllowDrop = true;
            _list.PreviewMouseLeftButtonDown += (s, e) =>
            {
                _dragStart = null;
                _keepsSelection = false;
                if (!CanChange || !(RowAt(e.OriginalSource) is ScriptRow row) || row.Line == null || IsInButton(e.OriginalSource)) return;
                _dragStart = e.GetPosition(_list);
                // Pressing on one of several selected commands can be the start of dragging all of them.
                _keepsSelection = _list.SelectedItems.Count > 1 && _list.SelectedItems.Contains(row) && Keyboard.Modifiers == ModifierKeys.None;
                if (!_keepsSelection) return;
                _list.Focus();
                e.Handled = true;
            };
            _list.PreviewMouseLeftButtonUp += (s, e) =>
            {
                if (_keepsSelection && RowAt(e.OriginalSource) is ScriptRow row) _list.SelectedItem = row;
                _dragStart = null;
                _keepsSelection = false;
            };
            _list.PreviewMouseMove += (s, e) =>
            {
                if (_dragStart == null || e.LeftButton != MouseButtonState.Pressed || Math.Abs(e.GetPosition(_list).Y - _dragStart.Value.Y) < SystemParameters.MinimumVerticalDragDistance * 2) return;
                _dragStart = null;
                _keepsSelection = false;
                if (SelectedLines.Count == 0) return;
                try { DragDrop.DoDragDrop(_list, new DataObject(typeof(ScriptEditor), this), DragDropEffects.Move); }
                finally { ShowDropLine(null); }
            };
            _list.PreviewDragOver += (s, e) =>
            {
                e.Handled = true;
                var point = e.GetPosition(_list);
                ScrollNear(point.Y);
                var place = e.Data.GetData(typeof(ScriptEditor)) == this ? FindDrop(point.Y) : null;
                e.Effects = place == null ? DragDropEffects.None : DragDropEffects.Move;
                ShowDropLine(place?.Item2);
            };
            _list.DragLeave += (s, e) => ShowDropLine(null);
            _list.PreviewDrop += (s, e) =>
            {
                e.Handled = true;
                ShowDropLine(null);
                if (e.Data.GetData(typeof(ScriptEditor)) == this && FindDrop(e.GetPosition(_list).Y) is Tuple<int, double> place) MoveSelectedTo(place.Item1);
            };
        }

        private static DependencyObject ParentOf(DependencyObject element) =>
            element is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);

        private static ScriptRow RowAt(object source)
        {
            var element = source as DependencyObject;
            while (element != null && !(element is ListBoxItem)) element = ParentOf(element);
            return (element as ListBoxItem)?.DataContext as ScriptRow;
        }

        private static bool IsInButton(object source)
        {
            for (var element = source as DependencyObject; element != null && !(element is ListBoxItem); element = ParentOf(element))
                if (element is ButtonBase) return true;
            return false;
        }

        /// <summary>Where the selected commands would go: the place among those of their script, and the height of the line which shows it.</summary>
        private Tuple<int, double> FindDrop(double y)
        {
            var lines = SelectedLines;
            if (lines.Count == 0 || lines.Any(l => l.Home != lines[0].Home)) return null;
            int place = 0;
            double? bottom = null;
            foreach (var row in Rows)
            {
                bool isOwn = row.Line != null && row.Line.Home == lines[0].Home;
                if (isOwn && _list.ItemContainerGenerator.ContainerFromItem(row) is ListBoxItem item)
                {
                    double top = item.TranslatePoint(new Point(), _list).Y;
                    if (y < top + item.ActualHeight / 2) return Tuple.Create(place, top);
                    bottom = top + item.ActualHeight;
                }
                if (isOwn) place++;
            }
            return bottom == null ? null : Tuple.Create(place, bottom.Value);
        }

        private void ScrollNear(double y)
        {
            const double edge = 24;
            if (y > edge && y < _list.ActualHeight - edge) return;
            var viewer = FindChild<ScrollViewer>(_list);
            if (y <= edge) viewer?.LineUp();
            else viewer?.LineDown();
        }

        private static T FindChild<T>(DependencyObject element) where T : DependencyObject
        {
            for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(element); i++)
            {
                var child = System.Windows.Media.VisualTreeHelper.GetChild(element, i);
                if ((child as T ?? FindChild<T>(child)) is T found) return found;
            }
            return null;
        }

        private void ShowDropLine(double? y)
        {
            if (_dropLine == null)
            {
                if (y == null || !(System.Windows.Documents.AdornerLayer.GetAdornerLayer(_list) is System.Windows.Documents.AdornerLayer layer)) return;
                layer.Add(_dropLine = new DropLine(_list));
            }
            _dropLine.Place = y;
        }

        /// <summary>Shows where something goes when it is dropped.</summary>
        private sealed class DropLine : System.Windows.Documents.Adorner
        {
            private double? _place;

            public DropLine(UIElement element) : base(element) { IsHitTestVisible = false; }

            public double? Place
            {
                set
                {
                    if (_place == value) return;
                    _place = value;
                    InvalidateVisual();
                }
            }

            protected override void OnRender(System.Windows.Media.DrawingContext drawing)
            {
                if (_place == null) return;
                double y = Math.Max(2, Math.Min(ActualHeight - 2, _place.Value));
                drawing.DrawRectangle(TryFindResource("Hex.Accent") as System.Windows.Media.Brush, null, new Rect(6, y - 1, Math.Max(0, ActualWidth - 12), 2));
            }
        }

        /// <summary>Moves the selected commands in front of another one of their script.</summary>
        /// <param name="place">The place of that command, counted from 0 before anything moves. One more than the last one for the end.</param>
        public void MoveSelectedTo(int place)
        {
            var lines = SelectedLines;
            if (lines.Count == 0 || !CanChange || lines.Any(l => l.Home != lines[0].Home)) return;
            var own = OwnLines(lines[0].Home).ToList();
            int first = lines.Min(own.IndexOf), last = lines.Max(own.IndexOf);
            int steps = place > last ? place - last - 1 : place < first ? place - first : 0;
            // Dropped on themselves, or between commands which do not follow each other.
            if (steps == 0 && last - first + 1 == lines.Count || !ConfirmShared(lines[0])) return;
            if (last - first + 1 != lines.Count)
            {
                Dialog.Error(this, "This change is not possible", "Only commands which follow each other can be moved together.");
                return;
            }
            bool isDone = Run(lines.Count == 1 ? $"Move {lines[0].Command.Name}" : $"Move {lines.Count} commands", program =>
            {
                for (int i = 0; i < Math.Abs(steps); i++)
                    if (!program.Move(lines, Math.Sign(steps))) break;
                return lines[0];
            });
            if (isDone) Select(lines.Select(l => l.Address).ToList());
        }

        #endregion

        private void Select(IEnumerable<int> addresses)
        {
            var set = new HashSet<int>(addresses);
            _loading = true;
            _list.SelectedItems.Clear();
            foreach (var row in Rows.Where(r => r.Line != null && set.Contains(r.Line.Address))) _list.SelectedItems.Add(row);
            _loading = false;
            ShowDetails();
        }

        public void CopySelected()
        {
            var lines = SelectedLines;
            if (lines.Count == 0) return;
            _clipboard = lines.Select(l => l.Clone()).ToList();
            _clipboardProgram = _program;
            // Jumps inside of what was copied stay inside.
            foreach (var line in _clipboard)
                foreach (var target in line.Targets.ToList())
                    if (lines.ToList().IndexOf(target.Value) is int place && place >= 0) line.SetTarget(target.Key, _clipboard[place]);
            try { Clipboard.SetText(string.Join("\r\n", lines.Select(l => FormatBytes(l.Bytes)))); }
            // Another program can have the clipboard. The commands can still be pasted here.
            catch (System.Runtime.InteropServices.ExternalException) { }
        }

        private void Paste(IReadOnlyList<ScriptLine> source, bool isSameProgram, string name)
        {
            var lines = SelectedLines;
            if (lines.Count == 0 || !ConfirmShared(lines[0])) return;
            var other = lines[lines.Count - 1];
            List<ScriptLine> added = null;
            Run(name, program =>
            {
                added = source.Select(l => l.Clone()).ToList();
                var next = NextOf(program, other);
                foreach (var line in added)
                    foreach (var target in line.Targets.ToList())
                    {
                        int place = source.ToList().IndexOf(target.Value);
                        // Commands of an older state may not exist anymore.
                        line.SetTarget(target.Key, place >= 0 ? added[place] : isSameProgram && program.Lines.Contains(target.Value) ? target.Value : next);
                    }
                program.Insert(other, true, added.ToArray());
                return added[0];
            });
            if (added != null) Select(added.Select(l => l.Address));
        }

        public void PasteCommands()
        {
            if (_clipboard != null && _clipboard.All(l => Library.Format.Commands.Contains(l.Command))) Paste(_clipboard, _clipboardProgram == _program, _clipboard.Count == 1 ? "Paste a command" : $"Paste {_clipboard.Count} commands");
        }

        private void DuplicateSelected()
        {
            var lines = SelectedLines;
            if (lines.Count > 0) Paste(lines, true, lines.Count == 1 ? $"Duplicate {lines[0].Command.Name}" : $"Duplicate {lines.Count} commands");
        }

        private readonly HashSet<string> _confirmed = new HashSet<string>();

        /// <summary>Asks once for every shared part, because it is easy to miss that others change as well.</summary>
        private bool ConfirmShared(ScriptLine line)
        {
            if (line.Home == CurrentHome || line.Home.IsPrivate) return true;
            string name = NameHome(line.Home);
            if (_confirmed.Contains(name)) return true;
            if (!Dialog.Confirm(this, "Change a shared part?", $"This command belongs to {name}. {FindReferences(line).Count} other script(s) use it as well.\n\nThe change applies to all of them. With “Make own copy” only this script changes.", "Change it for all")) return false;
            _confirmed.Add(name);
            return true;
        }

        private bool ConfirmSharers(ScriptLine line)
        {
            var names = Library.FindSharers(line);
            if (names.Count == 0) return true;
            string key = Library.DescribeShort(line);
            if (_confirmed.Contains(key)) return true;
            if (!Dialog.Confirm(this, "Change a shared value?", $"The game has this command only once for all of these: {string.Join(", ", names)}.\n\nThe change applies to all of them.", "Change it for all")) return false;
            _confirmed.Add(key);
            return true;
        }

        private void MakeOwnCopy(ScriptHome home)
        {
            var entry = CurrentEntry;
            if (entry != null) Run($"Own copy of {NameHome(home)}", program => program.MakeOwnCopy(entry, home));
        }

        private void ApplyBytes()
        {
            var home = CurrentHome;
            if (home == null) return;
            byte[] bytes;
            try { bytes = HexConvert.FromHexString(_bytes.Text); }
            catch (FormatException)
            {
                Dialog.Error(this, "This change is not possible", "There can only be hexadecimal digits here, two for every byte.");
                return;
            }
            string text = _bytes.Text;
            if (!Run("Bytes", program =>
            {
                program.ReplaceBytes(home, bytes);
                return home.Start;
            })) _bytes.Text = text;
        }

        private void ShowBytes(bool show)
        {
            _bytesView.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            _commandsView.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
            CommandManager.InvalidateRequerySuggested();
        }

        private void AskName()
        {
            var line = SelectedLines[0];
            string name = InputDialog.AskText(this, "Name this place", "Jumps to this command show the name. At the first command of a shared part, the whole part gets it. Leave it empty to have the automatic name again.", line.Name ?? "", true);
            if (name != null) SetName(line, name);
        }

        /// <summary>Names a command, so that jumps to it are easier to read. The names are in the ROM.</summary>
        public void SetName(ScriptLine line, string name)
        {
            if (name.Length == 0) name = null;
            if (name != line.Name) Run("Name a place", program =>
            {
                line.Name = name;
                return line;
            });
        }

        private void Jump()
        {
            var line = SelectedLines.FirstOrDefault();
            var target = line?.Targets.Select(t => t.Value).FirstOrDefault();
            if (target == null) return;
            _back.Push(line.Address);
            Reveal(target);
        }

        /// <summary>Selects a command, also in a shared part which is closed.</summary>
        public void Reveal(ScriptLine line)
        {
            var section = _sections.FirstOrDefault(s => s.Lines.Contains(line));
            if (section != null && !IsOpen(section) && !_toggled.Remove(section.Home)) _toggled.Add(section.Home);
            Refresh(line.Address);
            Dispatcher.BeginInvoke(new Action(() => (_list.ItemContainerGenerator.ContainerFromItem(_list.SelectedItem) as ListBoxItem)?.Focus()), System.Windows.Threading.DispatcherPriority.Background);
        }

        private void GoBack()
        {
            if (_back.Count > 0 && _program?.At(_back.Pop()) is ScriptLine line) Reveal(line);
        }

        #endregion

        #region Commands

        private void Bind()
        {
            bool HasLines() => _commandsView.Visibility == Visibility.Visible && _list.SelectedItems.Count > 0;
            bool CanEdit() => HasLines() && CanChange;
            Bind(InsertAbove, () => AskInsert(false), CanEdit);
            Bind(InsertBelow, () => AskInsert(true), CanEdit);
            Bind(ReplaceCommand, () =>
            {
                var line = SelectedLines[0];
                if (ConfirmShared(line) && AskCommand($"Replace “{line.Command.Name}”") is ScriptCommandFormat command) Replace(line, command);
            }, () => CanEdit() && _list.SelectedItems.Count == 1);
            Bind(ApplicationCommands.Delete, DeleteSelected, CanEdit);
            Bind(ApplicationCommands.Copy, CopySelected, HasLines);
            Bind(ApplicationCommands.Cut, () => { CopySelected(); DeleteSelected(); }, CanEdit);
            Bind(ApplicationCommands.Paste, PasteCommands, () => CanEdit() && _clipboard != null);
            Bind(Duplicate, DuplicateSelected, CanEdit);
            Bind(MoveUp, () => MoveSelected(-1), CanEdit);
            Bind(MoveDown, () => MoveSelected(1), CanEdit);
            Bind(JumpToTarget, Jump, () => HasLines() && SelectedLines.FirstOrDefault()?.Targets.Any() == true);
            Bind(NamePlace, AskName, () => HasLines() && _list.SelectedItems.Count == 1 && Library.CanName);
            Bind(JumpBack, GoBack, () => _back.Count > 0);
            CommandBindings.Add(new CommandBinding(ToggleSection, (s, e) =>
            {
                var section = ((ScriptRow)e.Parameter).Section;
                if (!_toggled.Remove(section.Home)) _toggled.Add(section.Home);
                Refresh(SelectedLines.FirstOrDefault()?.Address ?? -1);
            }));
            CommandBindings.Add(new CommandBinding(ShowReferences, (s, e) => ReferenceList.Show(this, "These scripts use this part as well. Click one to go there.", ((ScriptRow)e.Parameter).References)));
            CommandBindings.Add(new CommandBinding(OpenSection, (s, e) => OpenHome(((ScriptRow)e.Parameter).Section.Home), (s, e) => e.CanExecute = OpenHome != null));
            CommandBindings.Add(new CommandBinding(CopySection, (s, e) => MakeOwnCopy(((ScriptRow)e.Parameter).Section.Home), (s, e) => e.CanExecute = CurrentEntry != null && CanChange));
            _list.MouseDoubleClick += (s, e) =>
            {
                if (JumpToTarget.CanExecute(null, _list)) JumpToTarget.Execute(null, _list);
            };
            _list.PreviewMouseRightButtonDown += OnRightClick;
        }

        private void Bind(ICommand command, Action action, Func<bool> canExecute) => CommandBindings.Add(new CommandBinding(command, (s, e) => action(), (s, e) =>
        {
            // The number and text boxes have some of these as well.
            if (e.OriginalSource is TextBoxBase) return;
            e.CanExecute = canExecute();
            e.Handled = true;
        }));

        // The menu is for the command under the mouse, unless it is one of several which are selected.
        private void OnRightClick(object sender, MouseButtonEventArgs e)
        {
            var element = e.OriginalSource as DependencyObject;
            while (element != null && !(element is ListBoxItem)) element = element is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
            if (!(element is ListBoxItem item) || !(item.DataContext is ScriptRow row) || row.Line == null) return;
            if (!item.IsSelected) _list.SelectedItem = row;
            item.Focus();
            e.Handled = true;
        }

        private ContextMenu CreateMenu()
        {
            var menu = new ContextMenu();
            foreach (var command in new ICommand[] { InsertAbove, InsertBelow, ReplaceCommand, null, ApplicationCommands.Cut, ApplicationCommands.Copy, ApplicationCommands.Paste, Duplicate, null, MoveUp, MoveDown, null, JumpToTarget, JumpBack, NamePlace, null, ApplicationCommands.Delete })
                menu.Items.Add(command == null ? (object)new Separator() : new MenuItem { Command = command, CommandTarget = _list });
            return menu;
        }

        private void AddTool(string icon, ICommand command, string hint)
        {
            var button = new Button { Command = command, ToolTip = hint };
            button.SetResourceReference(StyleProperty, "Hex.IconButton");
            button.SetResourceReference(TagProperty, icon);
            _tools.Children.Add(button);
        }

        private void AddSegment(StackPanel panel, string text, bool isChecked, Action select, string hint)
        {
            var button = new RadioButton { Content = text, ToolTip = hint, IsChecked = isChecked, GroupName = "Segment" + panel.GetHashCode() };
            button.SetResourceReference(StyleProperty, "Hex.Segment");
            button.Checked += (s, e) => select();
            panel.Children.Add(button);
        }

        #endregion

        #region Choosing a command

        /// <summary>What a command does and which values it has, for choosing one.</summary>
        private void ShowPreview(StackPanel panel, ScriptCommandFormat command)
        {
            var heading = new TextBlock { Text = command.Name, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 6) };
            panel.Children.Add(heading);
            panel.Children.Add(CreateHint(command.IsUnknown ? "It is not known yet what this command does." : command.Description ?? ""));
            if (command.Ends) panel.Children.Add(CreateHint("It ends the script: commands behind it do not run."));
            var title = new TextBlock { Text = command.Arguments.Count == 0 ? "No values" : "Values", Margin = new Thickness(0, 14, 0, 4) };
            title.SetResourceReference(StyleProperty, "Hex.Label");
            panel.Children.Add(title);
            if (command.Arguments.Count == 0) panel.Children.Add(CreateHint("There is nothing to set. This command always does the same."));
            if (command.IsFixed) panel.Children.Add(CreateHint("They are part of the original code and cannot be changed in a new command."));
            foreach (var argument in command.Arguments)
            {
                var name = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
                name.Inlines.Add(new System.Windows.Documents.Run(argument.Name) { FontWeight = FontWeights.SemiBold });
                name.Inlines.Add(new System.Windows.Documents.Run(": " + DescribeRange(argument)));
                panel.Children.Add(name);
                if (!string.IsNullOrEmpty(argument.Description)) panel.Children.Add(CreateHint(argument.Description));
            }
        }

        /// <summary>What an argument can be, such as "0 to 255 frames, at first 48".</summary>
        private string DescribeRange(ScriptArgumentFormat argument)
        {
            string Name(IReadOnlyList<string> names)
            {
                const int most = 6;
                return string.Join(", ", names.Take(most)) + (names.Count > most ? $" and {names.Count - most} more" : "");
            }
            switch (argument.Type)
            {
                case ScriptArgumentType.Check: return argument.Default > 0 ? "on or off, at first on" : "on or off";
                case ScriptArgumentType.Skip:
                case ScriptArgumentType.Address: return "another command of the script";
                case ScriptArgumentType.List:
                    var items = DefinitionCatalog.Find(argument.ItemSource)?.Items;
                    return items == null ? "one of a list" : "one of " + Name(items.Where((x, i) => i <= argument.LargestNumber).Select(i => i.Name).ToList());
                case ScriptArgumentType.Choice: return "one of " + Name(argument.AllChoices.Select(c => c.Value).ToList());
            }
            long low = argument.Minimum ?? (argument.Signed ? -(argument.LargestNumber + 1) / 2 : 0), high = argument.Maximum ?? (argument.Signed ? argument.LargestNumber / 2 : argument.LargestNumber);
            string Format(long value) => argument.IsHex ? value.ToString("X", CultureInfo.InvariantCulture) : value.ToString("N0", CultureInfo.CurrentCulture);
            string text = $"{Format(low)} to {Format(high)}{(string.IsNullOrEmpty(argument.Unit) ? "" : " " + argument.Unit)}";
            if (argument.Values != null) text += ", with a list to choose from";
            return argument.Default is long usual && usual != low ? $"{text}, at first {Format(usual)}" : text;
        }

        private ScriptCommandFormat AskCommand(string title)
        {
            var window = new DialogWindow(this, title);
            window.MaxWidth = 860;
            var filter = new TextBox { Margin = new Thickness(0, 14, 0, 10), ToolTip = "Search by name, description or number" };
            var list = new ListBox { Height = 400, Width = 340 };
            var details = new StackPanel();
            var preview = new ScrollViewer { Content = details, Width = 400, Height = 400, Margin = new Thickness(20, 0, 0, 0), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
            var button = window.AddButton("Add", true, false);
            window.AddButton("Cancel", false, true);
            var groups = Library.Format.Commands.Select(c => c.Group).Where(g => g != null).Distinct().ToList();
            void Fill()
            {
                string text = filter.Text.Trim();
                list.Items.Clear();
                foreach (var group in Library.Format.Commands
                    .Where(c => text.Length == 0 || $"{c.Name} {c.Description} {c.Code:X2}".IndexOf(text, StringComparison.CurrentCultureIgnoreCase) >= 0)
                    .GroupBy(c => c.IsUnknown ? "Unknown" : c.Group ?? "Other").OrderBy(g => g.Key == "Unknown").ThenBy(g => groups.IndexOf(g.Key)))
                {
                    var heading = new TextBlock { Text = group.Key, FontWeight = FontWeights.SemiBold, FontSize = 12, Margin = new Thickness(0, 6, 0, 2) };
                    heading.SetResourceReference(TextBlock.ForegroundProperty, "Hex.TextMuted");
                    list.Items.Add(new ListBoxItem { Content = heading, IsEnabled = false });
                    foreach (var command in group) list.Items.Add(new ListBoxItem { Content = command.Name, Tag = command });
                }
                list.SelectedItem = list.Items.OfType<ListBoxItem>().FirstOrDefault(i => i.Tag != null);
            }
            ScriptCommandFormat Selected() => (list.SelectedItem as ListBoxItem)?.Tag as ScriptCommandFormat;
            list.SelectionChanged += (s, e) =>
            {
                details.Children.Clear();
                if (Selected() != null) ShowPreview(details, Selected());
                preview.ScrollToTop();
                button.IsEnabled = Selected() != null;
            };
            list.MouseDoubleClick += (s, e) => { if (Selected() != null) window.DialogResult = true; };
            filter.TextChanged += (s, e) => Fill();
            filter.PreviewKeyDown += (s, e) =>
            {
                if (e.Key != Key.Down && e.Key != Key.Up) return;
                int step = e.Key == Key.Down ? 1 : -1, place = list.SelectedIndex + step;
                while (place >= 0 && place < list.Items.Count && ((ListBoxItem)list.Items[place]).Tag == null) place += step;
                if (place >= 0 && place < list.Items.Count) list.SelectedIndex = place;
                list.ScrollIntoView(list.SelectedItem);
                e.Handled = true;
            };
            window.Add(filter);
            window.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { list, preview } });
            window.ContentRendered += (s, e) => Keyboard.Focus(filter);
            Fill();
            return window.ShowDialog() == true ? Selected() : null;
        }

        #endregion
    }
}
