using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace HexTools.Wpf
{
    /// <summary>A place which uses something, such as a script.</summary>
    public sealed class Reference
    {
        public string Name { get; set; }

        /// <summary>Goes there. Null when that is not possible, or when it is shown already.</summary>
        public Action Open { get; set; }
    }

    /// <summary>A link with the number of places which use something, and the window with their names.</summary>
    public static class ReferenceList
    {
        /// <param name="text">What it means that these are in the list.</param>
        /// <param name="open">Called instead of the action of the chosen reference, for windows which have to close first.</param>
        public static Button CreateLink(string text, IReadOnlyList<Reference> references, Action<Action> open = null)
        {
            var link = new Button { Content = $"References ×{references.Count}", ToolTip = "Shows what uses this", VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
            link.SetResourceReference(FrameworkElement.StyleProperty, "Hex.LinkButton");
            link.Click += (s, e) => Show(link, text, references, open);
            return link;
        }

        public static void Show(DependencyObject owner, string text, IReadOnlyList<Reference> references, Action<Action> open = null)
        {
            var chosen = Ask(owner, text, references);
            if (chosen == null) return;
            if (open != null) open(chosen);
            else chosen();
        }

        private static Action Ask(DependencyObject owner, string text, IReadOnlyList<Reference> references)
        {
            Action chosen = null;
            var window = new DialogWindow(owner, $"References ×{references.Count}");
            window.AddMessage(text);
            var list = new ListBox { MaxHeight = 380, Width = 420, Margin = new Thickness(0, 14, 0, 0) };
            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
            foreach (var reference in references)
            {
                var item = new ListBoxItem { Tag = reference, HorizontalContentAlignment = HorizontalAlignment.Stretch };
                var name = new TextBlock { Text = reference.Name, TextWrapping = TextWrapping.Wrap };
                if (reference.Open == null)
                {
                    item.IsEnabled = false;
                    name.SetResourceReference(TextBlock.ForegroundProperty, "Hex.TextMuted");
                }
                else
                {
                    item.Cursor = Cursors.Hand;
                    item.ToolTip = "Go there";
                    name.SetResourceReference(TextBlock.ForegroundProperty, "Hex.Accent");
                }
                item.Content = name;
                item.PreviewMouseLeftButtonUp += (s, e) => Choose(reference);
                list.Items.Add(item);
            }
            list.PreviewKeyDown += (s, e) =>
            {
                if (e.Key != Key.Enter && e.Key != Key.Space || !(list.SelectedItem is ListBoxItem item)) return;
                e.Handled = true;
                Choose((Reference)item.Tag);
            };
            window.Add(list);
            window.AddButton("Close", false, true);
            window.ShowDialog();
            return chosen;

            void Choose(Reference reference)
            {
                if (reference.Open == null) return;
                chosen = reference.Open;
                window.DialogResult = true;
            }
        }
    }
}
