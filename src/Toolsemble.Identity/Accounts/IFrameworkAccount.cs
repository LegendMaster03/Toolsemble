namespace Toolsemble.Identity;

/// <summary>Account information required by common Identity sign-in and claims infrastructure.</summary>
public interface IFrameworkAccount
{
    string DisplayName { get; }
    bool IsInteractiveAccount { get; }
}
