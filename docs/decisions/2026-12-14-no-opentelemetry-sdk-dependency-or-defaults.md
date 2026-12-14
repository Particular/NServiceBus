# NServiceBus Core takes no dependency on the OpenTelemetry SDK and leaves the SDK setup to the application

**Date:** 2026-12-14
**Pull request:** to be added
**Related:**

- [2026-01-07 OpenTelemetry enabled by default](2026-01-07-opentelemetry-enabled-by-default.md) makes the subscription in the OpenTelemetry configuration the only switch
- [2026-07-06 activity source per concern](2026-07-06-activity-source-per-concern.md) defines the sources a user subscribes to
- [2026-10-16 v11 meter `NServiceBus.Core`](2026-10-16-v11-meter-nservicebus-core.md) defines the meter a user subscribes to
- [#7936](https://github.com/Particular/NServiceBus/pull/7936) puts the endpoint name on the OpenTelemetry resource, not on a metric tag

The key words MUST, MUST NOT, SHOULD, SHOULD NOT, and MAY in this record have the meaning in BCP 14 ([RFC 2119](https://www.rfc-editor.org/rfc/rfc2119), [RFC 8174](https://www.rfc-editor.org/rfc/rfc8174)), but only when they are in capital letters.

## Context

NServiceBus Core emits traces and metrics through `ActivitySource` and `Meter` from `System.Diagnostics`. These types are part of the .NET runtime. Core does not reference an OpenTelemetry package. The application decides which telemetry it collects and where the telemetry goes. The application configures the OpenTelemetry SDK, subscribes to the NServiceBus sources and meter by name, and adds the exporters.

A user who configures this for the first time asks two questions:

1. Why does NServiceBus not provide `AddNServiceBusInstrumentation()` on the OpenTelemetry builders, like `AddRabbitMQInstrumentation()` or `AddNpgsql()`?
2. Why does NServiceBus not configure OpenTelemetry with sensible defaults, so that telemetry works without setup?

Both need code that references the OpenTelemetry SDK (the `OpenTelemetry` or `OpenTelemetry.Extensions.Hosting` package). This code can be in Core or in a separate package.

Constraints:

- **Each application configures OpenTelemetry.** The same configuration also registers the resource, the exporters, ASP.NET Core, the HTTP clients, the database client, and the transport SDK. NServiceBus is one source of many.
- **The application owns the export.** The exporter, the endpoint, the sampler, and the resource attributes depend on the environment of the application. Examples are an OTLP collector, Azure Monitor, and a vendor agent. Some applications do not use the OpenTelemetry SDK. They read `ActivitySource` and `Meter` through a different listener, for example a vendor agent.
- **The resource belongs to the process, not to the endpoint.** A process can host more than one endpoint. `service.name` and the other resource attributes describe the process. Thus an endpoint cannot set them.
- **The OpenTelemetry .NET guidance for library authors.** A library with native `ActivitySource` instrumentation needs no instrumentation package. The user registers the source with `AddSource`. A library needs a registration extension method only when its instrumentation holds state that belongs to the `TracerProvider`. NServiceBus holds no such state. The user configures options, such as metric tags, on the endpoint.
- **Public API stays for a major version.** To add a package later is not a breaking change. To remove a package or a dependency later is a breaking change.

A typical configuration for an endpoint on RabbitMQ that also serves HTTP is about 20 lines:

```csharp
builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource.AddService("Sales"))
    .WithTracing(tracing => tracing
        .AddSource("NServiceBus.*")
        .AddRabbitMQInstrumentation()
        .AddAspNetCoreInstrumentation()
        .AddHttpClientInstrumentation()
        .AddNpgsql()
        .AddOtlpExporter())
    .WithMetrics(metrics => metrics
        .AddMeter("NServiceBus.*")
        .AddAspNetCoreInstrumentation()
        .AddRuntimeInstrumentation()
        .AddOtlpExporter());
```

Two lines belong to NServiceBus. An NServiceBus extension method replaces these two lines with two other lines. It does not remove one of the other lines.

### What other libraries do

| Library | How a user enables its telemetry | Separate package |
| --- | --- | --- |
| MassTransit | `AddSource(DiagnosticHeaders.DefaultListenerName)` and `AddMeter(InstrumentationOptions.MeterName)`, with public constants in MassTransit. The community instrumentation package is marked as no longer needed. | No |
| Azure SDK (including Service Bus) | `AddSource("Azure.*")`. Tracing is marked experimental. | No |
| Brighter | `AddSource("Paramore.*")`, or a single call from `Paramore.Brighter.Extensions.OpenTelemetry` that configures tracing and metrics | Optional |
| Npgsql | `AddNpgsql()` from `Npgsql.OpenTelemetry`. Filters and span names are configured on the data source builder, not in the extension. | Yes |
| RabbitMQ.Client | `AddRabbitMQInstrumentation()` from `RabbitMQ.Client.OpenTelemetry`, prerelease at 1.0.0-rc.3. It subscribes to `RabbitMQ.Client.*` and accepts `RabbitMQTracingOptions`. Those options are static and process-wide, so two providers cannot have different options. | Yes |

None of these libraries references the OpenTelemetry SDK from its main package. None of them configures the exporters or the resource for the application. The messaging frameworks with native instrumentation (MassTransit, Azure SDK) document their source names. The separate packages hold options (RabbitMQ.Client) or contain only a source name (Npgsql).

NServiceBus had a separate package before. NServiceBus 7 had no native OpenTelemetry support. For that version, the community package [`NServiceBus.Extensions.Diagnostics.OpenTelemetry`](https://github.com/jbogard/NServiceBus.Extensions.Diagnostics.OpenTelemetry) added the instrumentation. Its repository states that nobody maintains it now, because the native support of NServiceBus 8 gives all of its functions. The package was necessary only while NServiceBus did not emit telemetry. When NServiceBus started to emit telemetry, the package had no more function.

Microsoft puts opinionated OpenTelemetry defaults in the application. The [.NET Aspire service defaults](https://learn.microsoft.com/en-us/dotnet/aspire/fundamentals/service-defaults) are a `ServiceDefaults` project in the solution. Its `ConfigureOpenTelemetry` method registers the exporters and the instrumentation. The team that owns the application changes this method. The defaults are application code, not library code.

The OpenTelemetry configuration can be in a project that does not reference the instrumented libraries. Each service in an Aspire solution references the `ServiceDefaults` project. The [Aspire guidance](https://aspire.dev/get-started/csharp-service-defaults/) says that other shared functions must not go in that project. The [eShop reference application](https://github.com/dotnet/eShop/blob/main/src/eShop.ServiceDefaults/Extensions.cs) calls `AddSource("Experimental.Microsoft.Extensions.AI")` from a `ServiceDefaults` project that does not reference that library. A name in a string needs no package reference. A constant or an extension method needs a package reference in each project that uses the shared configuration.

## Decision

1. **NServiceBus Core MUST NOT reference an OpenTelemetry package.** Core MUST emit telemetry only through `System.Diagnostics.ActivitySource` and `System.Diagnostics.Metrics.Meter`.
2. **NServiceBus MAY set defaults on the telemetry that it emits. It MUST NOT set defaults for the SDK setup.** Through `System.Diagnostics`, Core already does these things:
   - It turns on the instrumentation by default ([2026-01-07](2026-01-07-opentelemetry-enabled-by-default.md)).
   - It gives advice on histogram bucket boundaries, and declares units ([2026-11-05](2026-11-05-metric-bucket-advice-and-count-units.md)).
   - It filters header tags through an allow-list ([2022-07-15](2022-07-15-message-headers-become-span-tags-through-an-allow-list.md)).

   Core MUST NOT register a tracer provider, a meter provider, an exporter, a sampler, or a resource attribute. Core MUST NOT subscribe to its own sources.
3. **NServiceBus MUST NOT ship a registration extension method or a registration package.** The user configures NServiceBus like each other OpenTelemetry source in the process: `AddSource` for the activity sources, and `AddMeter` for the meter. The reasons:
   - An extension method only calls `AddSource` and `AddMeter`. The OpenTelemetry .NET guidance makes a registration extension method optional when the library holds no state that belongs to the provider. NServiceBus holds no such state, because its telemetry options are on the endpoint configuration.
   - The user still writes the rest of the OpenTelemetry configuration: the resource, the exporters, and the other libraries in the process. An extension method replaces two lines of approximately 20. It does not remove one of the other lines.
   - An extension method does not remove the need for documentation. The user must know that the extension method exists, which package contains it, and which package version agrees with the NServiceBus version. The documentation that gives this information can also give the source and meter names.
   - Each package is public API. Particular must version it, release it, and test it with each Core release. Particular must also keep its source and meter names the same as in Core. Without a package, the names in Core are the only contract.
   - Frameworks with native instrumentation, such as the Azure SDK, also document their source names and ship no package (see the table above). A user configures NServiceBus in the same way as these frameworks.
   - The community package for NServiceBus 7 stopped when NServiceBus started to emit telemetry (see above). A new package only gives a new name to the functions of the native support.
4. **The source names and the meter names are the public contract.**
   - docs.particular.net MUST list these names, with a configuration example.
   - The upgrade guide MUST list each name that changes in a major version.
   - The name of a new source or meter in Core MUST start with `NServiceBus.`. The wildcard `NServiceBus.*` then matches it.
5. **Options that change the telemetry of NServiceBus MUST stay on the endpoint configuration.** They MUST NOT go on the OpenTelemetry builders.

## Consequences

- Core does not add the OpenTelemetry SDK to applications that do not use it. Core does not set the SDK version for the application, and it does not have to follow the release cycle of the SDK.
- No telemetry shows until the user configures OpenTelemetry. Accepted: for NServiceBus and for each other library, the application must configure an exporter before telemetry leaves the process.
- The user copies the names from the documentation. A typing error or an old name exports nothing, and gives no error. Mitigation: the example in the documentation, and the wildcard `NServiceBus.*` for sources and meters. Accepted: an extension method removes this risk only for users who find and install it, and these users need the documentation to find it.
- The wildcard `NServiceBus.*` subscribes to each NServiceBus source and meter in the process. This includes the handler and recoverability sources, the meters of other packages such as `NServiceBus.Transport.SqlServer`, and each source or meter that a later version adds. Thus the exported volume can increase after an upgrade, without a change to the configuration. Mitigation: a user who wants only some sources names them ([2026-07-06](2026-07-06-activity-source-per-concern.md)). Accepted.
- The OpenTelemetry SDK also accepts `"*"`. This wildcard subscribes to each source and meter in the process, for example `System.Runtime` and `System.Net.Http`. Thus it does not replace `NServiceBus.*`.
- In v11, the meter gets a new name, and a new handler source is added. These changes break a configuration that names the old values. They do not break a configuration that uses `NServiceBus.*`, because the wildcard matches the old and the new meter name, and the handler source. Mitigation: the upgrade guide, and the v11 switch that lets users examine the new names before v11 ([2026-10-02](2026-10-02-single-switch-for-v11-opentelemetry-behaviors.md)). Accepted.
- If NServiceBus later needs state that belongs to a `TracerProvider` or `MeterProvider`, Particular can add a separate package. This is not a breaking change.

## Alternative approaches

### SDK setup defaults in Core

Core references `OpenTelemetry.Extensions.Hosting`. When the endpoint is hosted, Core calls `AddOpenTelemetry()` and subscribes to its sources and meter. Core can also register an OTLP exporter, and set the resource from the endpoint name. Rejected:

- Each application that uses NServiceBus gets the OpenTelemetry SDK. This includes applications that do not use OpenTelemetry, and applications that use a vendor agent as the listener.
- Core sets an SDK version for the application. The exporters and the instrumentation packages in the application have their own minimum versions.
- The exporters, the samplers, and the resource belong to the application. Defaults for them are wrong for most deployments. .NET Aspire also puts these defaults in the `ServiceDefaults` project of the application, not in a library. A process with more than one endpoint has no single endpoint name for `service.name`.
- A subscription to the sources without an exporter gives no telemetry. The user must still write the OpenTelemetry configuration.

### SDK setup defaults in a separate package

A package with a method such as `UseNServiceBusDefaults()` subscribes to the NServiceBus sources and meter, registers an OTLP exporter, and sets the resource. The dependency stays out of Core. The user installs the package to use it. Rejected:

- The package still makes decisions that belong to the application. An OTLP default is wrong for users of Azure Monitor or a vendor agent. A process with more than one endpoint has no single `service.name`.
- A user who needs a different exporter or resource must override the defaults. That is more work than to write the configuration.
- Without the exporter and the resource, the package is the registration extension method below.

### More defaults on what NServiceBus emits

The `System.Diagnostics` API lets a library set defaults on its own instruments and sources, for example more advisory parameters or a default set of tags. These defaults need no SDK dependency, and agree with this decision. NServiceBus MAY add them. Each default SHOULD have its own decision record, as for the bucket advice in [2026-11-05](2026-11-05-metric-bucket-advice-and-count-units.md), because a changed default changes the exported data. Not rejected, and not in the scope of this record.

### Extension methods in Core

`AddNServiceBusInstrumentation()` on `TracerProviderBuilder` and `MeterProviderBuilder`, in Core. Rejected. Core then references the `OpenTelemetry` package for each user, only to replace two lines in a configuration of approximately 20.

### A separate package with `AddNServiceBusInstrumentation()`

A `NServiceBus.Extensions.OpenTelemetry` package, as `RabbitMQ.Client.OpenTelemetry` or `Npgsql.OpenTelemetry`. The dependency stays out of Core. Rejected for now:

- The package replaces the same two lines. The user must still configure each other source, meter, and exporter.
- Particular must version and release one more package, and keep it the same as the source names in Core.
- NServiceBus has no state that belongs to the provider, so the package has nothing to hold.

If NServiceBus gets state that belongs to the provider, Particular MAY add the package. This is not a breaking change.

### An Aspire client integration for NServiceBus

A .NET Aspire client integration for NServiceBus subscribes to the NServiceBus sources and meter when the application adds an endpoint. [`Aspire.RabbitMQ.Client`](https://source.dot.net/Aspire.RabbitMQ.Client/AspireRabbitMQExtensions.cs.html) does this for RabbitMQ.Client:

```csharp
if (!settings.DisableTracing)
{
    builder.Services.AddOpenTelemetry()
        .WithTracing(traceBuilder => traceBuilder
            .AddSource(ActivitySourceName)
            .AddSource("RabbitMQ.Client.*"));
}
```

The same integration creates the connection, reads its settings from the configuration, and adds health checks. The user turns the tracing off with `DisableTracing`. The integration registers no exporter and no resource. These stay in the `ServiceDefaults` project of the application.

Not rejected:

- The integration already depends on the OpenTelemetry SDK. The dependency stays out of Core, as decision 1 requires.
- The integration sets no defaults for the SDK setup, as decision 2 requires.
- Particular ships no Aspire client integration for NServiceBus now. This decision does not create one.

If Particular builds an Aspire client integration for NServiceBus, that integration SHOULD register the sources. It SHOULD have a flag to turn this off, as `DisableTracing`.

### Public constants for the source and meter names

The approach of MassTransit: a call such as `AddSource(NServiceBusDiagnostics.SourceNames)` instead of string literals. The type name is not chosen yet. The team did not discuss this approach for this decision. This record lists it because a reader will probably propose it.

- It needs no SDK dependency. It prevents typing errors, and a changed name causes a compile error.
- A constant needs a reference to NServiceBus in the project that holds the OpenTelemetry configuration.
- A constant cannot express the wildcard.

It does not change the decision above. NServiceBus MAY add the constants in a minor version if users ask for them.
