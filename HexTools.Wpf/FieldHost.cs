using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using HexTools.Core;

namespace HexTools.Wpf
{
    /// <summary>A control which shows a ROM field.</summary>
    public interface IFieldControl
    {
        RomField Field { get; }
    }

    public sealed class FieldErrorEventArgs : EventArgs
    {
        public FieldErrorEventArgs(string field, string message)
        {
            Field = field;
            Message = message;
        }

        public string Field { get; }
        public string Message { get; }
    }

    /// <summary>Connects field controls to the scopes and lists around them.</summary>
    public static class FieldHost
    {
        /// <summary>Title of a page, used in the history. Set it on the root element of a page.</summary>
        public static readonly DependencyProperty PageProperty =
            DependencyProperty.RegisterAttached("Page", typeof(string), typeof(FieldHost), new PropertyMetadata(null));

        public static string GetPage(DependencyObject element) => (string)element.GetValue(PageProperty);
        public static void SetPage(DependencyObject element, string value) => element.SetValue(PageProperty, value);

        /// <summary>Raised when a value was refused. The main window shows these.</summary>
        public static event EventHandler<FieldErrorEventArgs> Error;

        public static bool InDesigner(DependencyObject element) => DesignerProperties.GetIsInDesignMode(element);

        private static DependencyObject Parent(DependencyObject element) =>
            LogicalTreeHelper.GetParent(element)
            ?? (element as FrameworkElement)?.TemplatedParent
            ?? (element is Visual ? VisualTreeHelper.GetParent(element) : null);

        private static IEnumerable<DependencyObject> Ancestors(DependencyObject element)
        {
            for (element = Parent(element); element != null; element = Parent(element)) yield return element;
        }

        /// <summary>Works out where the field is from its place in the tree, then loads it.</summary>
        public static void Load(FrameworkElement control, RomField field)
        {
            if (InDesigner(control)) return;
            OffsetScope inner = null;
            var context = new FieldContext();
            foreach (var ancestor in Ancestors(control))
            {
                if (ancestor is HexScope scope)
                {
                    var copy = scope.CreateScope();
                    if (inner == null) context.Scope = copy;
                    else inner.Parent = copy;
                    inner = copy;
                }
                if (context.Selector == null && ancestor is IRecordSelector selector) context.Selector = selector;
                if (context.Page.Length == 0 && GetPage(ancestor) is string page) context.Page = page;
            }
            field.Context = context;
            if (string.IsNullOrEmpty(field.Name)) field.Name = DisplayName(control);
            field.Load();
        }

        // "BattlePower" becomes "Battle Power".
        private static string DisplayName(FrameworkElement control) =>
            string.Concat(control.Name.TrimStart('_').Select((c, i) =>
                i > 0 && (char.IsUpper(c) && !char.IsUpper(control.Name[i - 1]) || char.IsDigit(c) && !char.IsDigit(control.Name[i - 1])) ? " " + c : c.ToString()));

        /// <summary>Reloads every field inside of an element, whether it is visible or not.</summary>
        public static void Reload(DependencyObject root)
        {
            if (root is RecordPage page)
            {
                page.ReloadFields();
                return;
            }
            if (root is FrameworkElement element && root is IFieldControl control) Load(element, control.Field);
            foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>().ToList()) Reload(child);
        }

        public static void Report(RomField field)
        {
            if (!string.IsNullOrEmpty(field.Error)) Report(field.Name, field.Error);
        }

        public static void Report(string name, string message) => Error?.Invoke(null, new FieldErrorEventArgs(name, message));
    }
}
