using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace HexTools.Wpf
{
    /// <summary>Locks what is inside until the user agrees to edit data which is not fully understood.</summary>
    [TemplatePart(Name = "PART_Unlock", Type = typeof(ToggleButton))]
    public class ExperimentalPanel : HeaderedContentControl
    {
        private static readonly DependencyPropertyKey IsUnlockedKey =
            DependencyProperty.RegisterReadOnly(nameof(IsUnlocked), typeof(bool), typeof(ExperimentalPanel), new PropertyMetadata(false));
        public static readonly DependencyProperty IsUnlockedProperty = IsUnlockedKey.DependencyProperty;

        /// <summary>Skips the question, see the preferences.</summary>
        public static bool SkipWarnings { get; set; }

        static ExperimentalPanel()
        {
            DefaultStyleKeyProperty.OverrideMetadata(typeof(ExperimentalPanel), new FrameworkPropertyMetadata(typeof(ExperimentalPanel)));
        }

        public bool IsUnlocked => (bool)GetValue(IsUnlockedProperty);

        public override void OnApplyTemplate()
        {
            base.OnApplyTemplate();
            if (!(GetTemplateChild("PART_Unlock") is ToggleButton button)) return;
            button.IsChecked = IsUnlocked;
            button.Click += (s, e) =>
            {
                bool unlock = button.IsChecked == true && (SkipWarnings || Dialog.Confirm(this, "Edit experimental data?",
                    $"{Header}: the meaning of this data is not fully known. Wrong values can crash the game.", "Enable editing"));
                button.IsChecked = unlock;
                SetValue(IsUnlockedKey, unlock);
            };
        }
    }
}
