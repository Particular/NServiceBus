namespace NServiceBus.Core.Tests.Sagas;

using System.Reflection;
using System.Reflection.Emit;
using System.Threading.Tasks;
using NServiceBus.Sagas;
using NUnit.Framework;

[TestFixture]
public class SagaMetadataCollectionTypeNameTests
{
    [Test]
    public void Should_find_saga_by_assembly_qualified_name()
    {
        var collection = new SagaMetadataCollection { SagaMetadata.Create<NamedSaga>() };

        Assert.That(collection.TryFindByTypeName(typeof(NamedSaga).AssemblyQualifiedName!, out var metadata), Is.True);
        Assert.That(metadata!.SagaType, Is.EqualTo(typeof(NamedSaga)));
    }

    [Test]
    public void Should_find_saga_by_full_name_and_assembly_name_with_another_version()
    {
        var collection = new SagaMetadataCollection { SagaMetadata.Create<NamedSaga>() };

        Assert.That(collection.TryFindByTypeName(WithAnotherVersion(typeof(NamedSaga).FullName!), out var metadata), Is.True);
        Assert.That(metadata!.SagaType, Is.EqualTo(typeof(NamedSaga)));
    }

    [Test]
    public void Should_find_saga_by_full_name_without_assembly()
    {
        var collection = new SagaMetadataCollection { SagaMetadata.Create<NamedSaga>() };

        Assert.That(collection.TryFindByTypeName(typeof(NamedSaga).FullName!, out var metadata), Is.True);
        Assert.That(metadata!.SagaType, Is.EqualTo(typeof(NamedSaga)));
    }

    [Test]
    public void Should_not_find_saga_with_another_assembly_name()
    {
        var collection = new SagaMetadataCollection { SagaMetadata.Create<NamedSaga>() };

        Assert.That(collection.TryFindByTypeName($"{typeof(NamedSaga).FullName}, OtherAssembly, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null", out _), Is.False);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void Should_treat_an_assembly_qualified_name_that_distinct_sagas_share_as_ambiguous(bool registerOriginalFirst)
    {
        var collection = CreateCollectionWithCopy(registerOriginalFirst);

        Assert.That(collection.TryFindByTypeName(typeof(NamedSaga).AssemblyQualifiedName!, out _), Is.False);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void Should_treat_a_full_name_that_distinct_sagas_share_as_ambiguous(bool registerOriginalFirst)
    {
        var collection = CreateCollectionWithCopy(registerOriginalFirst);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(collection.TryFindByTypeName(WithAnotherVersion(typeof(NamedSaga).FullName!), out _), Is.False);
            Assert.That(collection.TryFindByTypeName(typeof(NamedSaga).FullName!, out _), Is.False);
        }
    }

    [Test]
    public void Should_find_saga_again_when_the_same_type_is_registered_twice()
    {
        var collection = new SagaMetadataCollection { SagaMetadata.Create<NamedSaga>(), SagaMetadata.Create<NamedSaga>() };

        Assert.That(collection.TryFindByTypeName(typeof(NamedSaga).AssemblyQualifiedName!, out var metadata), Is.True);
        Assert.That(metadata!.SagaType, Is.EqualTo(typeof(NamedSaga)));
    }

    [Test]
    public void Should_resolve_saga_with_escaped_comma_only_in_the_matching_assembly()
    {
        var assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("SagasB"), AssemblyBuilderAccess.Run);
        var sagaType = assembly.DefineDynamicModule("SagasB").DefineType("N.A,B", TypeAttributes.Public, typeof(NamedSaga)).CreateType();
        Assert.That(sagaType.AssemblyQualifiedName, Does.StartWith(@"N.A\,B, SagasB,"));
        var collection = new SagaMetadataCollection { TypesInAnotherLoadContext.CreateSagaMetadata(sagaType) };

        using (Assert.EnterMultipleScope())
        {
            Assert.That(collection.TryFindByTypeName(sagaType.AssemblyQualifiedName!, out var exact), Is.True);
            Assert.That(exact?.SagaType, Is.EqualTo(sagaType));
            Assert.That(collection.TryFindByTypeName(sagaType.FullName!, out var fullName), Is.True);
            Assert.That(fullName?.SagaType, Is.EqualTo(sagaType));
            Assert.That(collection.TryFindByTypeName(@"N.A\,B, SagasB, Version=9.9.9.9, Culture=neutral, PublicKeyToken=null", out var skewed), Is.True);
            Assert.That(skewed?.SagaType, Is.EqualTo(sagaType));
            Assert.That(collection.TryFindByTypeName(@"N.A\,B, SagasA, Version=9.9.9.9, Culture=neutral, PublicKeyToken=null", out _), Is.False);
        }
    }

    static SagaMetadataCollection CreateCollectionWithCopy(bool registerOriginalFirst)
    {
        var copyType = TypesInAnotherLoadContext.GetCopyOf(typeof(NamedSaga));
        Assert.That(copyType, Is.Not.EqualTo(typeof(NamedSaga)));
        Assert.That(copyType.AssemblyQualifiedName, Is.EqualTo(typeof(NamedSaga).AssemblyQualifiedName));

        var original = SagaMetadata.Create<NamedSaga>();
        var copy = TypesInAnotherLoadContext.CreateSagaMetadata(copyType);

        return registerOriginalFirst ? [original, copy] : [copy, original];
    }

    static string WithAnotherVersion(string fullName) =>
        $"{fullName}, {typeof(NamedSaga).Assembly.GetName().Name}, Version=9.9.9.9, Culture=neutral, PublicKeyToken=null";

    public class StartNamedSaga : IMessage
    {
        public string CorrelationId { get; set; }
    }

    public class NamedSaga : Saga<NamedSaga.NamedSagaData>, IAmStartedByMessages<StartNamedSaga>
    {
        public Task Handle(StartNamedSaga message, IMessageHandlerContext context) => Task.CompletedTask;

        protected override void ConfigureHowToFindSaga(SagaPropertyMapper<NamedSagaData> mapper) =>
            mapper.MapSaga(s => s.CorrelationId).ToMessage<StartNamedSaga>(m => m.CorrelationId);

        public class NamedSagaData : ContainSagaData
        {
            public string CorrelationId { get; set; }
        }
    }
}
