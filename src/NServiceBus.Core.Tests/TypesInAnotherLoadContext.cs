namespace NServiceBus.Core.Tests;

using System;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using NServiceBus.Sagas;

// Loads a second copy of this test assembly, so its types are distinct types with the same assembly-qualified names.
static class TypesInAnotherLoadContext
{
    public static Type GetCopyOf(Type type) => copy.Value.GetType(type.FullName!, throwOnError: true)!;

    public static SagaMetadata CreateSagaMetadata(Type sagaType) =>
        (SagaMetadata)CreateSagaMetadataMethod.MakeGenericMethod(sagaType).Invoke(null, null)!;

    static readonly Lazy<Assembly> copy = new(() =>
        new AssemblyLoadContext(nameof(TypesInAnotherLoadContext)).LoadFromAssemblyPath(typeof(TypesInAnotherLoadContext).Assembly.Location));

    static readonly MethodInfo CreateSagaMetadataMethod = typeof(SagaMetadata).GetMethods()
        .Single(method => method.Name == nameof(SagaMetadata.Create) && method.GetGenericArguments().Length == 1 && method.GetParameters().Length == 0);
}
