#nullable enable

namespace NServiceBus;

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;

class EnvelopeComponent(EnvelopeComponent.Settings settings)
{
    public EnvelopeUnwrapper CreateUnwrapper(IServiceProvider serviceProvider)
        => new([.. settings.HandlerFactories.Select(factory => factory(serviceProvider))], serviceProvider.GetRequiredService<PipelineMetrics>());

    public class Settings
    {
        readonly Dictionary<Type, Func<IServiceProvider, IEnvelopeHandler>> factories = [];
        readonly Dictionary<string, Func<IServiceProvider, IEnvelopeWrapper>> wrapperFactories = new(StringComparer.Ordinal);

        public void AddEnvelopeHandler<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] THandler>() where THandler : IEnvelopeHandler
        {
            if (factories.ContainsKey(typeof(THandler)))
            {
                return;
            }

            // Create and cache the factory because the service provider is only available later
            // using CreateInstance instead of CreateFactory because the envelope handlers are instantiated only once and
            // kept alive for the lifetime of the endpoint
            factories.Add(typeof(THandler), static sp => ActivatorUtilities.CreateInstance<THandler>(sp));
        }

        public void AddEnvelopeWrapper<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TWrapper>() where TWrapper : IEnvelopeWrapper
        {
            // Keyed by the same name that EnvelopeFormat writes into a wrap decision.
            wrapperFactories.TryAdd(typeof(TWrapper).FullName!, static sp => ActivatorUtilities.CreateInstance<TWrapper>(sp));
        }

        public IReadOnlyCollection<Func<IServiceProvider, IEnvelopeHandler>> HandlerFactories => factories.Values;

        public IReadOnlyCollection<KeyValuePair<string, Func<IServiceProvider, IEnvelopeWrapper>>> WrapperFactories => wrapperFactories;
    }
}