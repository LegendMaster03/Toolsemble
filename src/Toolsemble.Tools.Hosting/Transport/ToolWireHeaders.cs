namespace Toolsemble.Tools.Hosting;

/// <summary>Wire namespace for server-only Tool capabilities and browser bootstrap metadata.
/// Existing installations can retain a prior prefix without exposing their naming to new hosts.</summary>
public sealed class ToolWireHeaders
{
    public ToolWireHeaders(string prefix = "X-Toolsemble-Tool-")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prefix);
        if (!prefix.EndsWith('-') || prefix.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-'))
            throw new ArgumentException("The wire prefix must be a hyphen-terminated HTTP field name.", nameof(prefix));
        Prefix = prefix;
    }
    public string Prefix { get; }
    public string AuthenticationPrefix => Prefix + "Auth-";
    public string AuthenticationTicket => AuthenticationPrefix + "Ticket";
    public string AuthenticationIntrospectionPath => AuthenticationPrefix + "Introspection-Path";
    public string LifecyclePrefix => Prefix + "Lifecycle-";
    public string LifecycleTicket => LifecyclePrefix + "Ticket";
    public string LifecycleIntrospectionPath => LifecyclePrefix + "Introspection-Path";
    public string DelegationPrefix => Prefix + "Delegation-";
    public string DelegationCapability => DelegationPrefix + "Capability";
    public string DelegationPath => DelegationPrefix + "Path";
    public string PrivateTunnelPrefix => Prefix + "Private-Tunnel-";
    public string PrivateTunnelCapability => PrivateTunnelPrefix + "Capability";
    public string ContextUrl => Prefix + "Context-Url";

    public bool IsReservedCapabilityHeader(string name) =>
        name.StartsWith(AuthenticationPrefix, StringComparison.OrdinalIgnoreCase)
        || name.StartsWith(LifecyclePrefix, StringComparison.OrdinalIgnoreCase)
        || name.StartsWith(DelegationPrefix, StringComparison.OrdinalIgnoreCase)
        || name.StartsWith(PrivateTunnelPrefix, StringComparison.OrdinalIgnoreCase);
}
