using Toolsemble.Core.Modes;
using System.Security.Claims;

namespace Toolsemble.Identity;

public enum AccountRoleInheritanceNodeKind
{
    GlobalRole,
    ScopedRole
}

public sealed record AccountRoleInheritanceNode(
    string Key,
    string DisplayName,
    AccountRoleInheritanceNodeKind Kind,
    string? GlobalRole,
    string? Scope,
    string? ScopedRole,
    IReadOnlyList<AccountRoleInheritanceNode> Children);

/// <summary>
/// Declares the global and mode-scoped role inheritance graph. Normal-mode
/// scoped capabilities are derived from the registry, while synthetic
/// Development authority is managed separately.
/// </summary>
public sealed class FrameworkRoleHierarchy
{
    private readonly IReadOnlyDictionary<string, AccountRoleInheritanceNode> GlobalNodes;
    private readonly IReadOnlySet<string> _normalModeIds;
    private readonly bool _allowAdditionalModeScopes;
    private readonly ScopedRolePolicy _scopedRoles;

    public FrameworkRoleHierarchy(IEnumerable<SiteModeDefinition> modes, ScopedRolePolicy? scopedRoles = null,
        bool allowAdditionalModeScopes = false)
    {
        ArgumentNullException.ThrowIfNull(modes);
        var registeredModes = modes.ToArray();
        _normalModeIds = registeredModes.Where(mode => mode.SupportsScopedEditor).Select(mode => mode.Id)
            .ToHashSet(StringComparer.Ordinal);
        _allowAdditionalModeScopes = allowAdditionalModeScopes;
        _scopedRoles = scopedRoles ?? new ScopedRolePolicy();
        GlobalNodes = BuildGlobalNodes(registeredModes, _scopedRoles);
    }

    public IEnumerable<string> GlobalRoleNames => GlobalNodes.Keys;

    // Owner is a synthetic super-root over every independent global-role tree. Its direct global
    // children are therefore exactly the top-level roles and are calculated when the hierarchy is
    // built rather than maintained as a second hard-coded list.
    public IReadOnlyList<string> TopLevelGlobalRoles =>
        GetGlobalRole(FrameworkAccountRoles.Owner).Children
            .Where(node => node.Kind == AccountRoleInheritanceNodeKind.GlobalRole && node.GlobalRole is not null)
            .Select(node => node.GlobalRole!)
            .ToArray();

    public AccountRoleInheritanceNode GetGlobalRole(string role) =>
        GlobalNodes.TryGetValue(role, out var node)
            ? node
            : throw new ArgumentOutOfRangeException(nameof(role), role, "Unknown global role.");

    public IReadOnlyList<AccountRoleInheritanceNode> GetInheritedNodes(string role) =>
        Flatten(GetGlobalRole(role).Children);

    public IReadOnlyList<string> GetInheritedGlobalRoles(string role) =>
        GetInheritedNodes(role)
            .Where(node => node.Kind == AccountRoleInheritanceNodeKind.GlobalRole && node.GlobalRole is not null)
            .Select(node => node.GlobalRole!)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

    public IReadOnlyList<AccountRoleInheritanceNode> GetInheritedScopedRoles(string role) =>
        GetInheritedNodes(role).Where(node => node.Kind == AccountRoleInheritanceNodeKind.ScopedRole).ToArray();

    public bool InheritsGlobalRole(string sourceRole, string targetRole) =>
        GetInheritedGlobalRoles(sourceRole).Contains(targetRole, StringComparer.Ordinal);

    public bool InheritsScopedRole(string sourceRole, string scope, string scopedRole) =>
        GetInheritedScopedRoles(sourceRole).Any(node =>
            string.Equals(node.Scope, scope, StringComparison.Ordinal)
            && string.Equals(node.ScopedRole, scopedRole, StringComparison.Ordinal));

    /// <summary>Evaluates explicit and inherited global roles against the configured hierarchy.</summary>
    public bool PrincipalHasGlobalRole(ClaimsPrincipal principal, string role)
    {
        if (!GlobalNodes.ContainsKey(role))
        {
            return false;
        }

        return principal.IsInRole(role)
            || GlobalRoleNames.Any(sourceRole =>
                principal.IsInRole(sourceRole) && InheritsGlobalRole(sourceRole, role));
    }

    /// <summary>Rejects unknown scopes and unavailable role names before evaluating claims or inherited authority.</summary>
    public bool PrincipalHasScopedRole(ClaimsPrincipal principal, string scope, string role)
    {
        if (!IsKnownScope(scope) || !_scopedRoles.IsAllowed(scope, role))
            return false;

        if (principal.HasClaim(AccountClaimTypes.ScopedRole, $"{scope}:{role}"))
        {
            return true;
        }

        // Global roles can provide semantic authority across every registered mode, including
        // modes that do not have a compile-time enum value. Keep these rules here so consumers do
        // not need to special-case inherited scoped roles themselves.
        if (string.Equals(role, FrameworkAccountRoles.Editor, StringComparison.Ordinal)
            && PrincipalHasGlobalRole(principal, FrameworkAccountRoles.GlobalEditor))
        {
            return true;
        }

        if (string.Equals(role, FrameworkAccountRoles.Tester, StringComparison.Ordinal)
            && PrincipalHasGlobalRole(principal, FrameworkAccountRoles.Dev))
        {
            return true;
        }

        return GlobalRoleNames.Any(sourceRole =>
            principal.IsInRole(sourceRole) && InheritsScopedRole(sourceRole, scope, role));
    }

    public IReadOnlyList<string> GetGlobalInheritanceSources(
        IEnumerable<string> directlyAssignedRoles,
        string targetRole) =>
        directlyAssignedRoles
            .Where(sourceRole => !string.Equals(sourceRole, targetRole, StringComparison.Ordinal))
            .Where(sourceRole => GlobalNodes.ContainsKey(sourceRole) && InheritsGlobalRole(sourceRole, targetRole))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

    public IReadOnlyList<string> GetScopedInheritanceSources(
        IEnumerable<string> directlyAssignedRoles,
        string scope,
        string scopedRole) =>
        directlyAssignedRoles
            .Where(_ => IsKnownScope(scope) && _scopedRoles.IsAllowed(scope, scopedRole))
            .Where(GlobalNodes.ContainsKey)
            .Where(sourceRole =>
                InheritsScopedRole(sourceRole, scope, scopedRole)
                || string.Equals(scopedRole, FrameworkAccountRoles.Editor, StringComparison.Ordinal)
                    && (string.Equals(sourceRole, FrameworkAccountRoles.GlobalEditor, StringComparison.Ordinal)
                        || InheritsGlobalRole(sourceRole, FrameworkAccountRoles.GlobalEditor))
                || string.Equals(scopedRole, FrameworkAccountRoles.Tester, StringComparison.Ordinal)
                    && (string.Equals(sourceRole, FrameworkAccountRoles.Dev, StringComparison.Ordinal)
                        || InheritsGlobalRole(sourceRole, FrameworkAccountRoles.Dev)))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

    // Additional scope handling is reserved for a legacy adapter that validates dynamic modes
    // at its request/store boundaries. New consumers default to the registered mode set.
    private bool IsKnownScope(string scope) => !string.IsNullOrWhiteSpace(scope)
        && (_normalModeIds.Contains(scope) || _allowAdditionalModeScopes);

    private static IReadOnlyDictionary<string, AccountRoleInheritanceNode> BuildGlobalNodes(IReadOnlyList<SiteModeDefinition> modes, ScopedRolePolicy scopedRoles)
    {
        // Only normal registered modes contribute Editor and Tester inheritance nodes.
        var editorChildren = modes.Where(mode => mode.SupportsScopedEditor)
            .Select(editorRole => new AccountRoleInheritanceNode(
                $"scoped:{editorRole.Id}:{FrameworkAccountRoles.Editor}",
                $"{editorRole.DisplayName} {FrameworkAccountRoles.Editor}",
                AccountRoleInheritanceNodeKind.ScopedRole,
                null,
                editorRole.Id,
                FrameworkAccountRoles.Editor,
                []))
            .ToArray();

        var testerChildren = modes.Where(mode => mode.SupportsScopedEditor)
            .Select(modeRole => new AccountRoleInheritanceNode(
                $"scoped:{modeRole.Id}:{FrameworkAccountRoles.Tester}",
                $"{modeRole.DisplayName} {FrameworkAccountRoles.Tester}",
                AccountRoleInheritanceNodeKind.ScopedRole,
                null,
                modeRole.Id,
                FrameworkAccountRoles.Tester,
                []))
            .ToArray();

        var globalEditor = new AccountRoleInheritanceNode(
            $"global:{FrameworkAccountRoles.GlobalEditor}",
            FrameworkAccountRoles.GlobalEditor,
            AccountRoleInheritanceNodeKind.GlobalRole,
            FrameworkAccountRoles.GlobalEditor,
            null,
            null,
            editorChildren);

        var admin = new AccountRoleInheritanceNode(
            $"global:{FrameworkAccountRoles.Admin}",
            FrameworkAccountRoles.Admin,
            AccountRoleInheritanceNodeKind.GlobalRole,
            FrameworkAccountRoles.Admin,
            null,
            null,
            [globalEditor]);

        var dev = new AccountRoleInheritanceNode(
            $"global:{FrameworkAccountRoles.Dev}",
            FrameworkAccountRoles.Dev,
            AccountRoleInheritanceNodeKind.GlobalRole,
            FrameworkAccountRoles.Dev,
            null,
            null,
            testerChildren);

        var additionalOwnerChildren = scopedRoles.OwnerContributions
            .Where(role => modes.Any(mode => mode.Id == role.Scope))
            .Select(role => new AccountRoleInheritanceNode(
                $"scoped:{role.Scope}:{role.Role}",
                $"{modes.Single(mode => mode.Id == role.Scope).DisplayName} {role.Role}",
                AccountRoleInheritanceNodeKind.ScopedRole,
                null, role.Scope, role.Role, []));

        var nonOwnerNodes = new[] { admin, globalEditor, dev };
        var inheritedGlobalRoles = nonOwnerNodes
            .SelectMany(node => Flatten(node.Children))
            .Where(node => node.Kind == AccountRoleInheritanceNodeKind.GlobalRole && node.GlobalRole is not null)
            .Select(node => node.GlobalRole!)
            .ToHashSet(StringComparer.Ordinal);
        var topLevelNodes = nonOwnerNodes
            .Where(node => node.GlobalRole is not null && !inheritedGlobalRoles.Contains(node.GlobalRole))
            .ToArray();

        var owner = new AccountRoleInheritanceNode(
            $"global:{FrameworkAccountRoles.Owner}",
            FrameworkAccountRoles.Owner,
            AccountRoleInheritanceNodeKind.GlobalRole,
            FrameworkAccountRoles.Owner,
            null,
            null,
            topLevelNodes.Concat(additionalOwnerChildren).ToArray());

        return new Dictionary<string, AccountRoleInheritanceNode>(StringComparer.Ordinal)
        {
            [FrameworkAccountRoles.Owner] = owner,
            [FrameworkAccountRoles.Admin] = admin,
            [FrameworkAccountRoles.GlobalEditor] = globalEditor,
            [FrameworkAccountRoles.Dev] = dev
        };
    }

    private static IReadOnlyList<AccountRoleInheritanceNode> Flatten(
        IEnumerable<AccountRoleInheritanceNode> roots)
    {
        var result = new List<AccountRoleInheritanceNode>();
        var visited = new HashSet<string>(StringComparer.Ordinal);

        void Visit(AccountRoleInheritanceNode node)
        {
            if (!visited.Add(node.Key))
            {
                return;
            }

            result.Add(node);
            foreach (var child in node.Children)
            {
                Visit(child);
            }
        }

        foreach (var root in roots)
        {
            Visit(root);
        }

        return result;
    }
}
