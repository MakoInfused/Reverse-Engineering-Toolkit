using System;
using System.Windows;
using System.Windows.Input;

namespace HexTools.Wpf
{
    /// <summary>
    /// The button next to a drop-down which leads to the place where the selected item can be edited.
    /// Only the program knows where that is, so it has to set <see cref="Describe"/> and <see cref="Open"/>. There are no buttons without them.
    /// </summary>
    public static class EditLink
    {
        /// <summary>Gets the name of a list and returns the name of the place where it is edited, or null when it cannot be edited.</summary>
        public static Func<string, string> Describe { get; set; } = list => null;

        /// <summary>Shows an item: the name of its list, and its number there.</summary>
        public static Action<string, int> Open { get; set; } = (list, index) => { };

        public static readonly RoutedUICommand Command = new RoutedUICommand("Edit", "Edit", typeof(EditLink), new InputGestureCollection { new KeyGesture(Key.E, ModifierKeys.Control) });

        /// <summary>Shows the button in the template of a drop-down.</summary>
        public static readonly DependencyProperty IsShownProperty = DependencyProperty.RegisterAttached("IsShown", typeof(bool), typeof(EditLink), new PropertyMetadata(false));
        public static bool GetIsShown(DependencyObject element) => (bool)element.GetValue(IsShownProperty);
        public static void SetIsShown(DependencyObject element, bool value) => element.SetValue(IsShownProperty, value);

        /// <summary>The tooltip of the button.</summary>
        public static readonly DependencyProperty HintProperty = DependencyProperty.RegisterAttached("Hint", typeof(string), typeof(EditLink), new PropertyMetadata(null));
        public static string GetHint(DependencyObject element) => (string)element.GetValue(HintProperty);
        public static void SetHint(DependencyObject element, string value) => element.SetValue(HintProperty, value);

        /// <summary>A drop-down which shows something that cannot be chosen. The button still works.</summary>
        public static readonly DependencyProperty IsFixedProperty = DependencyProperty.RegisterAttached("IsFixed", typeof(bool), typeof(EditLink), new PropertyMetadata(false));
        public static bool GetIsFixed(DependencyObject element) => (bool)element.GetValue(IsFixedProperty);
        public static void SetIsFixed(DependencyObject element, bool value) => element.SetValue(IsFixedProperty, value);

        internal static string FindPlace(ChoiceItem item) => item?.List == null ? null : Describe(item.List);
        internal static string CreateHint(ChoiceItem item) => FindPlace(item) is string place ? $"Edit “{item.Name}” ({place})" : "There is nothing to edit for this choice";
    }
}
