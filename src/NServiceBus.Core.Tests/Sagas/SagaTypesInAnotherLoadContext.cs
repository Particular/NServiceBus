namespace NServiceBus.Core.Tests.Sagas;

using System;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using NServiceBus.Sagas;

// Loads a second copy of this test assembly, so its saga types are distinct types with the same assembly-qualified names.
static class SagaTypesInAnotherLoadContext
{
    public static Type GetCopyOf(Type type) => copy.Value.GetType(type.FullName!, throwOnError: true)!;

    public static SagaMetadata CreateMetadata(Type sagaType) =>
        (SagaMetadata)CreateMethod.MakeGenericMethod(sagaType).Invoke(null, null)!;

    static readonly Lazy<Assembly> copy = new(() =>
        new AssemblyLoadContext("SagaTypesInAnotherLoadContext").LoadFromAssemblyPath(typeof(SagaTypesInAnotherLoadContext).Assembly.Location));

    static readonly MethodInfo CreateMethod = typeof(SagaMetadata).GetMethods()
        .Single(method => method.Name == nameof(SagaMetadata.Create) && method.GetGenericArguments().Length == 1 && method.GetParameters().Length == 0);
}
