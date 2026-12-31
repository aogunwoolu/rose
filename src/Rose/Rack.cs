using System;
using System.Windows;
using System.Windows.Media;

namespace Rose;

/// <summary>The crossed slats of a wine rack, along the top of settings. Only a pattern: it says nothing and does nothing.</summary>
public sealed class Rack : FrameworkElement
{
    public static readonly DependencyProperty InkProperty = DependencyProperty.Register(nameof(Ink), typeof(Brush), typeof(Rack), new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.AffectsRender));
    public Brush Ink { get => (Brush)GetValue(InkProperty); set => SetValue(InkProperty, value); }

    public Rack()
    {
        Height = 104; IsHitTestVisible = false; ClipToBounds = true;
        SetResourceReference(InkProperty, "Ink");
        // Clear at the top, gone by the time the page begins.
        OpacityMask = new LinearGradientBrush(new GradientStopCollection { new(Color.FromArgb(235, 0, 0, 0), 0), new(Color.FromArgb(200, 0, 0, 0), .4), new(Colors.Transparent, 1) }, 90);
    }

    // No part to play for a screen reader.
    protected override System.Windows.Automation.Peers.AutomationPeer? OnCreateAutomationPeer() => null;

    protected override void OnRender(DrawingContext d)
    {
        const double wide = 52; // from one crossing to the next
        var pen = new Pen(Ink, 2); pen.Freeze();
        // Whole diamonds from the middle out, so both edges match.
        var reach = Math.Ceiling((ActualWidth / 2 + ActualHeight) / wide);
        for (var i = -reach; i <= reach; i++)
        {
            var x = ActualWidth / 2 + i * wide;
            d.DrawLine(pen, new(x, 0), new(x + ActualHeight, ActualHeight));
            d.DrawLine(pen, new(x, 0), new(x - ActualHeight, ActualHeight));
        }
    }
}