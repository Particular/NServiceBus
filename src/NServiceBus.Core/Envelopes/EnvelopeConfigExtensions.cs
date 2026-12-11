#nullable enable

namespace NServiceBus;

using System;
using System.Diagnostics.CodeAnalysis;
using Features;

/// <summary>
/// Provides extensions to register envelope handlers.
/// </summary>
public static class EnvelopeConfigExtensions
{
    extension(FeatureConfigurationContext context)
    {
        /// <summary>
        /// Adds the envelope handler type.
        /// </summary>
        public void AddEnvelopeHandler<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] THandler>() where THandler : class, IEnvelopeHandler
        {
            ArgumentNullException.ThrowIfNull(context);

            context.Settings.Get<EnvelopeComponent.Settings>().AddEnvelopeHandler<THandler>();
        }

        /// <summary>
        /// Adds the envelope wrapper type. Wrap decisions name it by type.
        /// </summary>
        public void AddEnvelopeWrapper<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TWrapper>() where TWrapper : class, IEnvelopeWrapper
        {
            ArgumentNullException.ThrowIfNull(context);

            context.Settings.Get<EnvelopeComponent.Settings>().AddEnvelopeWrapper<TWrapper>();
        }
    }
}