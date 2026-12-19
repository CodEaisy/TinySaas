namespace CodEaisy.TinySaas.Interfaces;

/// <summary>Provides a tenant-owned service without transferring ownership to the request.</summary>
public interface ITenantScoped<out TService>
{
    /// <summary>The instance shared by requests for the current tenant.</summary>
    TService Value { get; }
}
