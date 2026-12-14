using Juice.Core.Interfaces;
using Juice.Core.Services;
using Juice.Infrastructure.Bluetooth;
using Juice.Infrastructure.Logitech;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Juice.Infrastructure;

public static class DependencyInjection
{
    /// <summary>
    /// Registers the battery monitor, its providers and their dependencies.
    /// The host must register <see cref="ILoggerFactory"/> before calling this method.
    /// </summary>
    /// <param name="services">Service collection of the host.</param>
    /// <param name="knownDevicesFilePath">devices.json: paired Logitech devices and Bluetooth audio devices remembered between runs.</param>
    /// <param name="refreshInterval">Polling interval; defaults to <see cref="BatteryMonitorService.DefaultInterval"/>.</param>
    public static IServiceCollection AddJuiceMonitoring(
        this IServiceCollection services,
        string knownDevicesFilePath,
        TimeSpan? refreshInterval = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(knownDevicesFilePath);

        services.AddSingleton<ILogitechKnownDeviceStore>(_ => new JsonLogitechKnownDeviceStore(knownDevicesFilePath));
        services.AddSingleton<IBluetoothKnownDeviceStore>(_ => new JsonBluetoothKnownDeviceStore(knownDevicesFilePath));

        services.AddSingleton<ILogitechReceiverScanner>(sp =>
        {
            var loggerFactory = sp.GetRequiredService<ILoggerFactory>();
            return new LogitechReceiverScanner(
                loggerFactory.CreateLogger<LogitechReceiverScanner>(),
                loggerFactory);
        });

        services.AddSingleton<LogitechBatteryProvider>(sp =>
            new LogitechBatteryProvider(
                sp.GetRequiredService<ILogitechReceiverScanner>(),
                sp.GetRequiredService<ILoggerFactory>().CreateLogger<LogitechBatteryProvider>(),
                knownDeviceStore: sp.GetRequiredService<ILogitechKnownDeviceStore>()));

        services.AddSingleton<IBluetoothPnpSource, SetupApiBluetoothPnpSource>();

        services.AddSingleton<BluetoothBatteryProvider>(sp =>
            new BluetoothBatteryProvider(
                sp.GetRequiredService<IBluetoothPnpSource>(),
                sp.GetRequiredService<ILoggerFactory>().CreateLogger<BluetoothBatteryProvider>(),
                knownDeviceStore: sp.GetRequiredService<IBluetoothKnownDeviceStore>()));

        services.AddSingleton<IDeviceBatteryProvider>(sp => sp.GetRequiredService<LogitechBatteryProvider>());
        services.AddSingleton<IDeviceBatteryProvider>(sp => sp.GetRequiredService<BluetoothBatteryProvider>());

        services.AddSingleton<IBatteryMonitorService>(sp =>
            new BatteryMonitorService(
                sp.GetRequiredService<IEnumerable<IDeviceBatteryProvider>>(),
                sp.GetRequiredService<ILoggerFactory>().CreateLogger<BatteryMonitorService>(),
                refreshInterval));

        return services;
    }
}
