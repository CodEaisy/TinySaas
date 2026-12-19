using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CodEaisy.TinySaas.Interfaces;
using Microsoft.Extensions.Options;

namespace CodEaisy.TinySaas.Stores
{
    /// <summary>
    /// use configuration file as tenant store
    /// </summary>
    /// <typeparam name="TTenant"></typeparam>
    public class ConfigTenancyOptions<TTenant> where TTenant : ITenant
    {
        /// <summary>
        /// list of available tenants
        /// </summary>
        public List<TTenant> Tenants { get; set; } = [];
    }

    /// <summary>
    /// Depends on ConfigTenancyOption_T
    /// </summary>
    /// <typeparam name="T"></typeparam>
    public class ConfigTenantStore<T> : ITenantStore<T> where T: class, ITenant
    {
        private readonly FrozenDictionary<string, T> _allTenants;
        private readonly IEnumerable<T> _tenants;

        /// <summary>
        /// ctor
        /// </summary>
        /// <param name="options"></param>
        public ConfigTenantStore(IOptions<ConfigTenancyOptions<T>> options)
        {
            _allTenants = options.Value.Tenants.ToFrozenDictionary(x => x.Identifier, StringComparer.Ordinal);
            _tenants = _allTenants.Values;
        }

        /// <summary>
        /// get tenant by identifier
        /// </summary>
        /// <param name="identifier"></param>
        /// <returns>tenant</returns>
        public ValueTask<T> GetTenant(string identifier)
        {
            T tenant = default;

            if(!string.IsNullOrEmpty(identifier))
                _allTenants.TryGetValue(identifier, out tenant);

            return new ValueTask<T>(tenant);
        }

        /// <summary>
        /// get an enumerable containing all tenants
        /// </summary>
        /// <returns>all tenant</returns>
        public ValueTask<IEnumerable<T>> GetAllTenants()
        {
            return new ValueTask<IEnumerable<T>>(_tenants);
        }
    }
}
