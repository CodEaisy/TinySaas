using System;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;

namespace CodEaisy.TinySaas.Internals;

internal static class ApplicationServices
{
    // The built-in provider has no parent scope. Share closed application singletons,
    // but let the tenant provider activate scoped, transient and open generic services
    // (in particular the options caches) against the tenant's own registrations.
    public static ServiceDescriptor[] Snapshot(IServiceProvider root, IServiceCollection services)
    {
        var result = services.ToArray();
        var groups = result.Index()
            .Where(entry => !entry.Item.ServiceType.IsGenericTypeDefinition && entry.Item.ServiceKey != KeyedService.AnyKey)
            .GroupBy(entry => (entry.Item.ServiceType, entry.Item.ServiceKey));

        foreach (var group in groups)
        {
            if (!group.Any(entry => NeedsSharing(entry.Item)))
                continue;

            var (type, key) = group.Key;
            if (group.Count() == 1)
            {
                var (index, descriptor) = group.First();
                result[index] = Share(root, descriptor);
                continue;
            }

            // A single GetService would substitute the last registration for every
            // element. Match the host's IEnumerable<T> in registration order instead.
            using var scope = root.CreateScope();
            var instances = scope.ServiceProvider.GetKeyedServices(type, key).ToArray();
            int position = 0;
            foreach (var (index, descriptor) in group)
            {
                if (NeedsSharing(descriptor))
                    result[index] = ServiceDescriptor.KeyedSingleton(type, key, instances[position]);
                position++;
            }
        }

        return result;
    }

    private static bool NeedsSharing(ServiceDescriptor descriptor) =>
        descriptor.Lifetime == ServiceLifetime.Singleton &&
        (descriptor.IsKeyedService ? descriptor.KeyedImplementationInstance : descriptor.ImplementationInstance) == null;

    private static ServiceDescriptor Share(IServiceProvider root, ServiceDescriptor descriptor)
    {
        var type = descriptor.ServiceType;
        var key = descriptor.ServiceKey;
        var implementation = descriptor.IsKeyedService ? descriptor.KeyedImplementationType : descriptor.ImplementationType;

        // Keep ordinary type registrations lazy. For disposables and factories whose
        // return type is unknown, only an instance registration leaves disposal to the host.
        if (implementation != null && !typeof(IDisposable).IsAssignableFrom(implementation)
            && !typeof(IAsyncDisposable).IsAssignableFrom(implementation))
        {
            return ServiceDescriptor.KeyedSingleton(type, key, (_, _) => root.GetRequiredKeyedService(type, key));
        }

        return ServiceDescriptor.KeyedSingleton(type, key, root.GetRequiredKeyedService(type, key));
    }
}
