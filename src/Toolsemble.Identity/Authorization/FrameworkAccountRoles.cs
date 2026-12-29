namespace Toolsemble.Identity;

/// <summary>Global and standard mode-scoped role names shared by the framework.</summary>
public static class FrameworkAccountRoles
{
    public const string Owner = "Owner";
    public const string Admin = "Admin";
    public const string GlobalEditor = "Global Editor";
    public const string Dev = "Dev";
    public const string Editor = "Editor";
    public const string Tester = "Tester";

    public static IReadOnlyList<string> AdminManaged { get; } = [GlobalEditor];
    public static IReadOnlyList<string> UiAssignable { get; } = [Admin, GlobalEditor, Dev];
    public static IReadOnlyList<string> Privileged { get; } = [Admin, Dev];
    public static IReadOnlyList<string> TrustedPrivileged { get; } = [Owner, Admin, Dev];
}

/// <summary>An installation's additional scoped role and whether its Owner inherits it.</summary>
public sealed record ScopedRoleContribution(string Scope, string Role, bool OwnerInherits = true);

/// <summary>Standard Editor/Tester capabilities plus explicitly contributed scoped roles.</summary>
public sealed class ScopedRolePolicy
{
    private readonly IReadOnlyList<ScopedRoleContribution> _contributions;
    public ScopedRolePolicy(IEnumerable<ScopedRoleContribution>? contributions = null)
    {
        _contributions = (contributions ?? []).ToArray();
        if (_contributions.Any(role => string.IsNullOrWhiteSpace(role.Scope)
            || string.IsNullOrWhiteSpace(role.Role)
            || role.Role is FrameworkAccountRoles.Editor or FrameworkAccountRoles.Tester))
            throw new ArgumentException("Additional scoped roles require a scope and a nonstandard role name.");
        if (_contributions.GroupBy(role => (role.Scope, role.Role)).Any(group => group.Count() > 1))
            throw new ArgumentException("Duplicate scoped role contributions.");
    }

    public IReadOnlyList<string> ForScope(string scope) =>
        new[] { FrameworkAccountRoles.Editor, FrameworkAccountRoles.Tester }
            .Concat(_contributions.Where(role => role.Scope == scope).Select(role => role.Role))
            .ToArray();

    public bool IsAllowed(string scope, string role) => ForScope(scope).Contains(role, StringComparer.Ordinal);

    public IReadOnlyList<ScopedRoleContribution> OwnerContributions =>
        _contributions.Where(role => role.OwnerInherits).ToArray();
}
