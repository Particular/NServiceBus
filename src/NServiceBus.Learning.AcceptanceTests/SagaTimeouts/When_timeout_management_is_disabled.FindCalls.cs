namespace NServiceBus.AcceptanceTests.SagaTimeouts;

using System.Collections.Generic;
using System.Threading.Tasks;

// The management API calls are in another part of the sagas, which the source generator does not inspect, so the runtime exception is what protects them.
public partial class When_timeout_management_is_disabled
{
    public partial class SagaOptOutEndpoint
    {
        public partial class OptedOutSaga
        {
            Task<IReadOnlyList<SagaTimeout<Fired>>> FindAll() => FindTimeouts<Fired>(_ => true);
        }
    }

    public partial class EndpointOptOutEndpoint
    {
        public partial class EndpointOptedOutSaga
        {
            Task<IReadOnlyList<SagaTimeout<Fired>>> FindAll() => FindTimeouts<Fired>(_ => true);
        }
    }
}
