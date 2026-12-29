namespace NServiceBus.Sagas
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics.CodeAnalysis;
    using Configuration.AdvancedExtensibility;
    using Settings;

    /// <summary>
    /// Custom settings related to the outbox feature.
    /// </summary>
    public class SagaSettings : ExposeSettings
    {
        internal const string DisableVerifyingIfEntitiesAreShared = "Sagas.DisableVerifyingIfEntitiesAreShared";

        internal SagaSettings(SettingsHolder settings) : base(settings)
        {
        }

        /// <summary>
        /// Disabled the best practice validator to guard against sharing saga data entities between different saga types.
        /// </summary>
        public void DisableBestPracticeValidation()
        {
            Settings.Set(DisableVerifyingIfEntitiesAreShared, true);
        }

        /// <summary>
        /// Turns off saga timeout management for every saga of the endpoint. <c>RequestTimeout</c> sends fire-and-forget delayed messages and the timeout management APIs throw.
        /// Timeouts that were stored before still fire and are removed from storage.
        /// </summary>
        [Experimental("NSBEXP0001")]
        public void DisableTimeoutManagement() => Settings.Set(SagaTimeoutManagement.DisabledForEndpointKey, true);

        /// <summary>
        /// Turns off saga timeout management for one saga type. <c>RequestTimeout</c> sends fire-and-forget delayed messages and the timeout management APIs throw.
        /// Timeouts that were stored before still fire and are removed from storage.
        /// </summary>
        /// <typeparam name="TSaga">The saga type.</typeparam>
        [Experimental("NSBEXP0001")]
        public void DisableTimeoutManagement<TSaga>() where TSaga : Saga
        {
            var disabled = Settings.GetOrDefault<HashSet<Type>>(SagaTimeoutManagement.DisabledSagaTypesKey);
            if (disabled is null)
            {
                disabled = [];
                Settings.Set(SagaTimeoutManagement.DisabledSagaTypesKey, disabled);
            }

            disabled.Add(typeof(TSaga));
        }
    }
}

namespace NServiceBus
{
    using System;
    using Sagas;

    /// <summary>
    /// Configuration methods for Sagas.
    /// </summary>
    public static class SagasConfigExtensions
    {
        /// <summary>
        /// Configures the saga feature.
        /// </summary>
        /// <param name="config">The <see cref="EndpointConfiguration" /> instance to apply the settings to.</param>
        public static SagaSettings Sagas(this EndpointConfiguration config)
        {
            ArgumentNullException.ThrowIfNull(config);
            return new SagaSettings(config.Settings);
        }
    }
}