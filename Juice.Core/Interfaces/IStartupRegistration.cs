namespace Juice.Core.Interfaces;

/// <summary>Controls whether the application starts with Windows.</summary>
public interface IStartupRegistration
{
    bool IsEnabled { get; }

    void SetEnabled(bool enabled);
}
