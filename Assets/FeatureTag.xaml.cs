using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace TailscaleClient.Assets;

public sealed partial class FeatureTag : UserControl
{
    private string TagText = "";
    private string ToolTipText = "";
    private readonly Windows.UI.Color Tint;

    public FeatureTag(string text, string tooltip)
    {
        InitializeComponent();
        TagText = text;
        ToolTipText = tooltip;
    }

    public FeatureTag(string text, string tooltip, Windows.UI.Color background) : this(text, tooltip)
    {
        Tint = background;

        // Brushes looked up in code don't follow theme changes, so recompute the tint.
        Loaded += (s, e) => UpdateTint();
        ActualThemeChanged += (s, e) => UpdateTint();
    }

    private void UpdateTint()
    {
        // Same alpha as CardBackgroundFillColorDefaultBrush in each theme.
        var alpha = ActualTheme == ElementTheme.Light ? (byte)0xB3 : (byte)0x0D;
        TagPanel.Background = new SolidColorBrush(Windows.UI.Color.FromArgb(alpha, Tint.R, Tint.G, Tint.B));
    }
}

