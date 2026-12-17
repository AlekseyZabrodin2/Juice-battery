using Juice.Core.Models;
using Juice.UI.Wpf.Notifications;

namespace Juice.Tests.Notifications;

public sealed class NotificationSoundCatalogTests
{
    [Fact]
    public void BuildChoices_ContainsNoneSystemAndCustom()
    {
        var choices = NotificationSoundCatalog.BuildChoices();
        Assert.Contains(choices, item => item.Id == "none");
        Assert.Contains(choices, item => item.Id == "sys-exclamation");
        Assert.Contains(choices, item => item.Id == "custom");
    }

    [Fact]
    public void ToChoiceId_AndFromChoice_RoundTripCustomPath()
    {
        var settings = new NotificationSoundSettings
        {
            Kind = NotificationSoundKind.Custom,
            CustomPath = @"C:\Sounds\low.wav"
        };

        var id = NotificationSoundCatalog.ToChoiceId(settings);
        Assert.Equal("custom", id);

        var choice = NotificationSoundCatalog.BuildChoices().First(item => item.Id == "custom");
        var restored = NotificationSoundCatalog.FromChoice(choice, @"C:\Sounds\low.wav");
        Assert.Equal(NotificationSoundKind.Custom, restored.Kind);
        Assert.Equal(@"C:\Sounds\low.wav", restored.CustomPath);
    }

    [Fact]
    public void ResolveWindowsMediaPath_RejectsPathTricks()
    {
        Assert.Null(NotificationSoundPlayer.ResolveWindowsMediaPath(@"..\Windows\explorer.exe"));
        Assert.Null(NotificationSoundPlayer.ResolveWindowsMediaPath(@"C:\Windows\Media\ding.wav"));
    }
}
