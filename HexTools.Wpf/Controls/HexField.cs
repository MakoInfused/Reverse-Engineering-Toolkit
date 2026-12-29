using System.Windows;
using System.Windows.Controls;

namespace HexTools.Wpf
{
    /// <summary>A label above a control.</summary>
    public class HexField : HeaderedContentControl
    {
        static HexField()
        {
            DefaultStyleKeyProperty.OverrideMetadata(typeof(HexField), new FrameworkPropertyMetadata(typeof(HexField)));
        }
    }
}
