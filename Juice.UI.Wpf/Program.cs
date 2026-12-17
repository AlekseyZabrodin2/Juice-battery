using Velopack;

namespace Juice.UI.Wpf;

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Velopack must see the real process entry point: it handles install/update/uninstall
        // hooks and exits before any WPF window or SingleInstance lock is created.
        VelopackApp.Build().Run();

        var app = new App();
        app.InitializeComponent();
        app.Run();
    }
}
