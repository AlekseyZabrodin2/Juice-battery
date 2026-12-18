using System.Windows;
using Juice.Core.Services;

namespace Juice.UI.Wpf.Tray;

/// <summary>Small modal dialog to give a device a custom name. Opened from the device tray menu.</summary>
public partial class RenameDeviceWindow : Window
{
    public RenameDeviceWindow(string currentName)
    {
        InitializeComponent();
        NameBox.Text = currentName;
        Loaded += (_, _) =>
        {
            NameBox.Focus();
            NameBox.SelectAll();
        };
    }

    /// <summary>Trimmed name entered by the user. Null means "use the name from Windows" (blank input or reset).</summary>
    public string? Result { get; private set; }

    private void Save_OnClick(object sender, RoutedEventArgs e)
    {
        Result = DeviceNameOverrides.Normalize(NameBox.Text);
        DialogResult = true;
    }

    private void Reset_OnClick(object sender, RoutedEventArgs e)
    {
        Result = null;
        DialogResult = true;
    }

    private void Cancel_OnClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}
