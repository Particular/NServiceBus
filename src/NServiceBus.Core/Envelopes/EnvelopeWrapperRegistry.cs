#nullable enable

namespace NServiceBus;

using System;
using System.Collections.Generic;

// Creates each registered wrapper once per endpoint, from the root service provider on first use.
sealed class EnvelopeWrapperRegistry(EnvelopeComponent.Settings settings)
{
    public IEnvelopeWrapper Get(string wrapperName, IServiceProvider rootProvider)
    {
        var instances = wrappers ?? CreateWrappers(rootProvider);

        return instances.TryGetValue(wrapperName, out var wrapper)
            ? wrapper
            : throw new Exception($"The envelope wrapper '{wrapperName}' is not registered. Register it with AddEnvelopeWrapper<T>() in a feature.");
    }

    Dictionary<string, IEnvelopeWrapper> CreateWrappers(IServiceProvider rootProvider)
    {
        lock (sync)
        {
            wrappers ??= CreateInstances(rootProvider);
            return wrappers;
        }
    }

    Dictionary<string, IEnvelopeWrapper> CreateInstances(IServiceProvider rootProvider)
    {
        var instances = new Dictionary<string, IEnvelopeWrapper>(StringComparer.Ordinal);
        foreach (var (name, factory) in settings.WrapperFactories)
        {
            instances.Add(name, factory(rootProvider));
        }
        return instances;
    }

    readonly object sync = new();
    volatile Dictionary<string, IEnvelopeWrapper>? wrappers;
}