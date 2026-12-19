using Microsoft.Extensions.DependencyInjection;
using NServiceBus.Configuration.AdvancedExtensibility;

static class KeyedDependencyInjectionScenario
{
    public static void Run()
    {
        var services = new ServiceCollection();
        var local = services.CreateKeyedServiceCollection("endpoint");
        local.AddSingleton<Dependency>();
        local.AddSingleton<IService, OrdinaryService>();
        local.AddKeyedTransient<IService, FirstService>("first");
        local.AddKeyedTransient<IService, SecondService>("second");

        using var root = services.BuildServiceProvider();
        var provider = root.GetKeyedServiceProvider(local);
        var dependency = provider.GetRequiredService<Dependency>();
        var ordinary = provider.GetRequiredService<IService>();
        var keyed = provider.GetRequiredKeyedService<IService>("first");
        var ordinaryServices = provider.GetServices<IService>().ToArray();
        var keyedServices = provider.GetKeyedServices<IService>("first").ToArray();
        var allServices = provider.GetKeyedServices<IService>(KeyedService.AnyKey).ToArray();

        if (ordinary is not OrdinaryService || ordinary.Dependency != dependency ||
            ordinaryServices is not [var singleton] || singleton != ordinary)
        {
            throw new InvalidOperationException("The endpoint did not resolve its local singleton and dependency.");
        }

        if (keyed is not FirstService || keyed.Dependency != dependency ||
            keyedServices is not [FirstService first] || first.Dependency != dependency)
        {
            throw new InvalidOperationException("The endpoint did not resolve the service registered under 'first'.");
        }

        if (allServices.Length != 3 || allServices.Count(service => service is OrdinaryService) != 1 ||
            allServices.Count(service => service is FirstService) != 1 || allServices.Count(service => service is SecondService) != 1 ||
            allServices.Any(service => service.Dependency != dependency))
        {
            throw new InvalidOperationException("AnyKey did not resolve all three local services with their shared dependency.");
        }

        Console.WriteLine("KEYED-DI-SUCCESS");
    }

    public sealed class Dependency;

    public interface IService
    {
        Dependency Dependency { get; }
    }

    public sealed class OrdinaryService(Dependency dependency) : IService
    {
        public Dependency Dependency => dependency;
    }

    public sealed class FirstService(Dependency dependency) : IService
    {
        public Dependency Dependency => dependency;
    }

    public sealed class SecondService(Dependency dependency) : IService
    {
        public Dependency Dependency => dependency;
    }
}
