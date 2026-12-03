namespace NServiceBus.Core.Tests.Pipeline;

using NUnit.Framework;
using Transport;

[TestFixture]
public class PipelineRootContextTests
{
    [Test]
    public void Header_return_scope_returns_registered_headers_on_dispose()
    {
        var pool = new HeaderPool(maxPoolSize: 4);
        var owner = new FakeRootContext(pool);
        var headers = owner.RentHeaders();
        headers["key"] = "value";

        using (owner.TrackHeaderReturns())
        {

            using (Assert.EnterMultipleScope())
            {
                Assert.That(headers["key"], Is.EqualTo("value"), "Registered headers stay readable inside the scope.");
                Assert.That(pool.Count, Is.Zero, "Nothing is pooled before the scope ends.");
            }
        }

        using (Assert.EnterMultipleScope())
        {
            Assert.That(headers, Is.Empty);
            Assert.That(pool.Count, Is.EqualTo(1));
        }
    }

    [Test]
    public void Header_return_scope_can_be_disposed_more_than_once()
    {
        var pool = new HeaderPool(maxPoolSize: 4);
        var owner = new FakeRootContext(pool);
        _ = owner.RentHeaders();

        var scope = owner.TrackHeaderReturns();
        scope.Dispose();
        scope.Dispose();

        Assert.That(pool.Count, Is.EqualTo(1), "A second dispose must not pool the dictionary again.");
    }
}
