using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Juice.Core.Interfaces;
using Juice.Core.Models;

namespace Juice.UI.Wpf.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    public MainViewModel(IBatteryMonitorService monitor)
    {
        ArgumentNullException.ThrowIfNull(monitor);
        RefreshCommand = new AsyncRelayCommand(() => monitor.RefreshAsync());
    }

    public ObservableCollection<DeviceCardViewModel> Devices { get; } = new();

    public IAsyncRelayCommand RefreshCommand { get; }

    [ObservableProperty]
    private bool _hasNoDevices = true;

    /// <summary>Applies a monitoring snapshot. Must be called on the UI thread.</summary>
    public void ApplySnapshot(BatterySnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var present = snapshot.Devices.Select(d => d.DeviceId).ToHashSet(StringComparer.Ordinal);
        for (var i = Devices.Count - 1; i >= 0; i--)
        {
            if (!present.Contains(Devices[i].DeviceId))
            {
                Devices.RemoveAt(i);
            }
        }

        foreach (var device in snapshot.Devices)
        {
            var card = Devices.FirstOrDefault(c => c.DeviceId == device.DeviceId);
            if (card is null)
            {
                card = new DeviceCardViewModel();
                Devices.Add(card);
            }

            card.Update(device);
        }

        HasNoDevices = Devices.Count == 0;
    }
}
