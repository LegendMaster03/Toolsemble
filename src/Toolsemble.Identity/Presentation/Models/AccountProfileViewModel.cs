namespace Toolsemble.Identity;

/// <summary>Browser-visible account profile. Password hashes, tokens and role assignments are not part of the view model.</summary>
public sealed record AccountProfileViewModel(string Email, string DisplayName);
