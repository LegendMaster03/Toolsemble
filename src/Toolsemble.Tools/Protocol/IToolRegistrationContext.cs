namespace Toolsemble.Tools;

/// <summary>Registration-scoped protocol context independent of its ticket store.</summary>
public interface IToolRegistrationContext
{
    string RegistrationKey { get; }
}
