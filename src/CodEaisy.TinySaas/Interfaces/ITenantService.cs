using System.Threading.Tasks;

namespace CodEaisy.TinySaas.Interfaces
{
    /// <summary>
    /// tenant accessor as a service
    /// </summary>
    /// <typeparam name="T"></typeparam>
    public interface ITenantService<T> where T: ITenant
    {
        /// <summary>
        /// get current tenant
        /// </summary>
        /// <returns>tenant</returns>
        Task<T> GetTenant();

        /// <summary>Resolve the current tenant without allocating a task for synchronous stores.</summary>
        ValueTask<T> GetTenantAsync() => new(GetTenant());
    }
}
