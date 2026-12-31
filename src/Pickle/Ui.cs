using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Pickle;

/// <summary>Small pieces the bead and the panel share.</summary>
internal static class Ui
{
    public static readonly FontFamily Glyphs = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    public const string Globe = "", Pin = "", Clock = "", History = "", Plus = "", Close = "", Find = "", Gear = "", File = "", Bell = "", Check = "", Right = "", Down = "";

    public static bool Still => !SystemParameters.ClientAreaAnimation;

    public static TextBlock Text(string s, double size = 13, string ink = "Ink", bool bold = false)
    {
        var t = new TextBlock { Text = s, FontSize = size, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        if (bold) t.FontWeight = FontWeights.SemiBold;
        t.SetResourceReference(TextBlock.ForegroundProperty, ink);
        return t;
    }

    public static TextBlock Glyph(string g, double size = 13, string ink = "Ink2") { var t = Text(g, size, ink); t.FontFamily = Glyphs; return t; }

    public static Button Button(object content, string name, Action click, string style = "Plain")
    {
        var b = new Button { Content = content, Style = (Style)Application.Current.FindResource(style), ToolTip = name };
        AutomationProperties.SetName(b, name);
        b.Click += (_, e) => { e.Handled = true; click(); };
        return b;
    }

    /// <summary>The icon and name at the top of a section.</summary>
    public static FrameworkElement Heading(ImageSource? icon, string name, bool everywhere)
    {
        var row = new DockPanel { LastChildFill = true };
        FrameworkElement pic = icon is not null ? new Image { Source = icon, Width = 18, Height = 18 } : Glyph(everywhere ? Globe : Pin, 15);
        pic.Margin = new Thickness(0, 0, 9, 0);
        pic.Width = 18;
        RenderOptions.SetBitmapScalingMode(pic, BitmapScalingMode.HighQuality);
        DockPanel.SetDock(pic, Dock.Left);
        row.Children.Add(pic);
        row.Children.Add(Text(name, 12, "Ink2", bold: true));
        AutomationProperties.SetHeadingLevel(row, AutomationHeadingLevel.Level2);
        return row;
    }

    public static Rectangle Rule() { var r = new Rectangle { Height = 1 }; r.SetResourceReference(Shape.FillProperty, "Line"); return r; }

    public static Button Tick(Note n, Action done) => Button(new object(), $"Done, clear it: {n.Title}", done, "Tick");
}
