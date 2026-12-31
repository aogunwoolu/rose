using System.Diagnostics;
using System.Windows;

namespace Rose;

/// <summary>The Store build's first run: says what Rose looks at and where it goes. Nothing is looked at until somebody agrees.</summary>
public partial class WelcomeWindow : Window
{
    public bool WithWindows => StartupSwitch.IsChecked == true;

    public WelcomeWindow() => InitializeComponent();

    private void Start_Click(object sender, RoutedEventArgs e) => DialogResult = true;
    private void NotNow_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void Privacy_Click(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo("https://buffet-apps.vercel.app/privacy") { UseShellExecute = true });
}