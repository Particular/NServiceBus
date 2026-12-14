# NServiceBus Core takes no dependency on the OpenTelemetry SDK and leaves the SDK setup to the application

**Date:** 2026-12-14
**Pull request:** to be added
**Related:**

- [2026-01-07 OpenTelemetry enabled by default](2026-01-07-opentelemetry-enabled-by-default.md) makes the subscription in the OpenTelemetry configuration the only switch
- [2026-07-06 activity source per concern](2026-07-06-activity-source-per-concern.md) defines the sources a user subscribes to
- [2026-10-16 v11 meter `NServiceBus.Core`](2026-10-16-v11-meter-nservicebus-core.md) defines the meter a user subscribes to
- [#7936](https://github.com/Particular/NServiceBus/pull/7936) puts the endpoint name on the OpenTelemetry resource, not on a metric tag

## Context

NServiceBus Core emits traces and metrics through `ActivitySource` and `Meter` from `System.Diagnostics`. These types are part of the .NET runtime. Core does not reference any OpenTelemetry package. The application decides what is collected and where it goes. It configures the OpenTelemetry SDK, subscribes to the NServiceBus sources and meter by name, and adds exporters.

A user who configures this for the first time asks two questions:

1. Why does NServiceBus not provide `AddNServiceBusInstrumentation()` on the OpenTelemetry builders, like `AddRabbitMQInstrumentation()` or `AddNpgsql()`?
2. Why does NServiceBus not configure OpenTelemetry with sensible defaults, so that telemetry works without any setup?

Both need code that references the OpenTelemetry SDK (the `OpenTelemetry` or `OpenTelemetry.Extensions.Hosting` package). It can live in Core or in a separate package.

Constraints:

- **Every application configures OpenTelemetry anyway.** The same configuration also registers the resource, the exporters, ASP.NET Core, HTTP clients, the database client, and the transport SDK. NServiceBus is one source among them.
- **The application owns the export.** The exporter, the endpoint, the sampler, and the resource attributes depend on the environment of the application, such as an OTLP collector, Azure Monitor, or a vendor agent. Some applications do not use the OpenTelemetry SDK. They read `ActivitySource` and `Meter` through another listener, for example a vendor agent.
- **The resource is per process, and an endpoint is not.** A process can host more than one endpoint. `service.name` and the other resource attributes describe the process, so an endpoint cannot set them for itself.
- **The OpenTelemetry .NET guidance for library authors.** A library with native `ActivitySource` instrumentation needs no instrumentation package. The user registers the source with `AddSource`. A registration extension method is needed only when the instrumentation holds state tied to the `TracerProvider`. NServiceBus holds no such state. Options such as metric tags are configured on the endpoint.
- **Public API is kept for a major version.** A package added later is not a breaking change. A package or dependency removed later is.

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

Two lines belong to NServiceBus. An NServiceBus extension would replace them one for one. It would not remove any of the other lines.

### What other libraries do

| Library | How a user enables its telemetry | Separate package |
| --- | --- | --- |
| MassTransit | `AddSource(DiagnosticHeaders.DefaultListenerName)` and `AddMeter(InstrumentationOptions.MeterName)`, with public constants in MassTransit. The community instrumentation package is marked as no longer needed. | No |
| Azure SDK (including Service Bus) | `AddSource("Azure.*")`. Tracing is marked experimental. | No |
| Brighter | `AddSource("Paramore.*")`, or a single call from `Paramore.Brighter.Extensions.OpenTelemetry` that configures tracing and metrics | Optional |
| Npgsql | `AddNpgsql()` from `Npgsql.OpenTelemetry`. Filters and span names are configured on the data source builder, not in the extension. | Yes |
| RabbitMQ.Client | `AddRabbitMQInstrumentation()` from `RabbitMQ.Client.OpenTelemetry`, prerelease at 1.0.0-rc.3. It subscribes to `RabbitMQ.Client.*` and accepts `RabbitMQTracingOptions`. Those options are static and process-wide, so two providers cannot have different options. | Yes |

None of these libraries references the OpenTelemetry SDK from its main package, and none configures exporters or the resource for the application. Messaging frameworks that instrument natively (MassTransit, Azure SDK) document their source names. The separate packages either carry options (RabbitMQ.Client) or wrap a source name (Npgsql).

NServiceBus has had a separate package before. Before NServiceBus 8 had native OpenTelemetry support, the community package [`NServiceBus.Extensions.Diagnostics.OpenTelemetry`](https://github.com/jbogard/NServiceBus.Extensions.Diagnostics.OpenTelemetry) added instrumentation to NServiceBus 7. Its repository states that it is no longer maintained, because the native support provides all of its functionality. The package was needed while NServiceBus did not emit telemetry itself. Once NServiceBus emitted it, the package had nothing left to do.

Microsoft puts opinionated OpenTelemetry defaults in the application. The [.NET Aspire service defaults](https://learn.microsoft.com/en-us/dotnet/aspire/fundamentals/service-defaults) are a `ServiceDefaults` project in the solution. Its `ConfigureOpenTelemetry` method registers the exporters and the instrumentation, and the team that owns the application edits it. The defaults are application code, not part of a library.

The OpenTelemetry configuration can live in a project that does not reference the instrumented libraries. Every service in an Aspire solution references the `ServiceDefaults` project, and the [Aspire guidance](https://aspire.dev/get-started/csharp-service-defaults/) says not to put other shared functionality in it. The [eShop reference application](https://github.com/dotnet/eShop/blob/main/src/eShop.ServiceDefaults/Extensions.cs) calls `AddSource("Experimental.Microsoft.Extensions.AI")` from a `ServiceDefaults` project that does not reference that library. A name in a string needs no package reference. A constant or an extension method needs one in every project that uses the shared configuration.

## Decision

1. **NServiceBus Core references no OpenTelemetry package.** It emits telemetry only through `System.Diagnostics.ActivitySource` and `System.Diagnostics.Metrics.Meter`.
2. **NServiceBus sets defaults on what it emits, and none on the SDK setup.** Through `System.Diagnostics`, Core turns instrumentation on by default ([2026-01-07](2026-01-07-opentelemetry-enabled-by-default.md)), advises histogram bucket boundaries and declares units ([2026-11-05](2026-11-05-metric-bucket-advice-and-count-units.md)), and filters header tags through an allow-list ([2022-07-15](2022-07-15-message-headers-become-span-tags-through-an-allow-list.md)). It does not register a tracer or meter provider, exporters, samplers, or resource attributes, and it does not subscribe its own sources.
3. **NServiceBus ships no registration extension or package.** Users configure NServiceBus like any other OpenTelemetry source in the process: `AddSource` for the activity sources and `AddMeter` for the meter. The reasons:
   - An extension would only call `AddSource` and `AddMeter`. The OpenTelemetry .NET guidance makes a registration extension optional when the library holds no state tied to the provider. NServiceBus holds none, because its telemetry options live on the endpoint configuration.
   - The user still writes the rest of the OpenTelemetry configuration: the resource, the exporters, and the other libraries in the process. An extension replaces two lines of about 20, one for one, and removes none of the others.
   - An extension does not remove the need for documentation. The user has to learn that the extension exists, which package contains it, and which version matches their NServiceBus version. The source and meter names are documented in the same place.
   - Each package is public API. Particular has to version, release, and test it against every Core release, and keep its source and meter names in step with Core. Without a package, the names in Core are the only contract.
   - Frameworks that instrument natively, such as the Azure SDK, also document their source names and ship no package (see the table above). Users who configure those frameworks configure NServiceBus the same way.
   - The community package for NServiceBus 7 was retired once NServiceBus emitted telemetry natively (see above). A new package would only rename what the native support already provides.
4. **The source and meter names are the public contract.** docs.particular.net lists them with a configuration snippet. The upgrade guide lists every name that changes in a major version. A new source or meter in Core gets a name that starts with `NServiceBus.`, so that the wildcard `NServiceBus.*` matches it.
5. **Options that change what NServiceBus emits stay on the endpoint configuration**, not on the OpenTelemetry builders.

## Consequences

- Core does not bring the OpenTelemetry SDK into applications that do not use it. It also does not constrain the SDK version an application picks, and it does not have to follow the SDK's release cycle.
- Telemetry does not appear until the user configures OpenTelemetry. Accepted: the application has to configure an exporter before any telemetry leaves the process, for NServiceBus or any other library.
- Users must copy the names from the documentation. A typo or an outdated name exports nothing, with no error. Mitigation: the documentation snippet, and the wildcard `NServiceBus.*` for sources and meters. Accepted: an extension removes this risk only for users who find and install the extension, and they need the documentation to do that.
- The wildcard `NServiceBus.*` subscribes to every NServiceBus source and meter in the process. This includes the handler and recoverability sources, the meters of other packages such as `NServiceBus.Transport.SqlServer`, and each source or meter that a later version adds. The exported volume can grow after an upgrade without a configuration change. Mitigation: a user who wants a subset names the sources ([2026-07-06](2026-07-06-activity-source-per-concern.md)). Accepted.
- The OpenTelemetry SDK also accepts `"*"`. It subscribes to every source and meter in the process, such as `System.Runtime` and `System.Net.Http`, so it is not a replacement for `NServiceBus.*`.
- The v11 rename of the meter and the new handler source break configurations that name the old values. A configuration that uses `NServiceBus.*` is not affected, because the wildcard matches the old and the new meter name and the handler source. Mitigation: the upgrade guide, and the v11 switch that lets users verify the new names before v11 ([2026-10-02](2026-10-02-single-switch-for-v11-opentelemetry-behaviors.md)). Accepted.
- If NServiceBus later needs state tied to a `TracerProvider` or `MeterProvider`, a separate package can be added without a breaking change.

## Alternative approaches

### SDK setup defaults in Core

Core references `OpenTelemetry.Extensions.Hosting` and, when an endpoint is hosted, calls `AddOpenTelemetry()` to subscribe its sources and meter. It could also register an OTLP exporter and set the resource from the endpoint name. Rejected:

- Every application that uses NServiceBus would get the OpenTelemetry SDK, including applications that do not use OpenTelemetry or that listen through a vendor agent.
- Core would set an SDK version for the application. Exporters and instrumentation packages in the application require their own minimum versions.
- Exporters, samplers, and the resource belong to the application. Defaults for them would be wrong for most deployments. .NET Aspire also puts these defaults in the application's `ServiceDefaults` project, not in a library. A process with more than one endpoint has no single endpoint name for `service.name`.
- Subscribing the sources without an exporter adds nothing, because the user still has to write the OpenTelemetry configuration.

### SDK setup defaults in a separate package

A package with a call such as `UseNServiceBusDefaults()` subscribes the NServiceBus sources and meter, registers an OTLP exporter, and sets the resource. It keeps the dependency out of Core, and the user opts in by installing it. Rejected. It still makes the application's choices for it: an OTLP default is wrong for users of Azure Monitor or a vendor agent, and a process with more than one endpoint has no single `service.name`. A user who needs a different exporter or resource has to override the defaults, which is more work than writing them. Without the exporter and resource, the package is the registration extension below.

### More defaults on what NServiceBus emits

Defaults that the `System.Diagnostics` API lets a library set on its own instruments and sources, such as more advisory parameters or a default set of tags. They need no SDK dependency and fit this decision. Each one is decided on its own, as for the bucket advice in [2026-11-05](2026-11-05-metric-bucket-advice-and-count-units.md), because a changed default changes the exported data. Not rejected, and outside the scope of this record.

### Extension methods in Core

`AddNServiceBusInstrumentation()` on `TracerProviderBuilder` and `MeterProviderBuilder`, defined in Core. Rejected. Core would reference the `OpenTelemetry` package for every user, to replace two lines in a configuration of about 20.

### A separate package with `AddNServiceBusInstrumentation()`

A `NServiceBus.Extensions.OpenTelemetry` package, like `RabbitMQ.Client.OpenTelemetry` or `Npgsql.OpenTelemetry`. It keeps the dependency out of Core. Rejected for now. It replaces the same two lines, and the user must still configure every other source, meter, and exporter. It adds a package to version, release, and keep in sync with Core's source names. NServiceBus has no provider-scoped state for it to carry. It can be added later without a breaking change if that changes.

### An Aspire client integration for NServiceBus

A .NET Aspire client integration for NServiceBus subscribes the NServiceBus sources and meter when the application adds an endpoint. [`Aspire.RabbitMQ.Client`](https://source.dot.net/Aspire.RabbitMQ.Client/AspireRabbitMQExtensions.cs.html) does this for RabbitMQ.Client:

```csharp
if (!settings.DisableTracing)
{
    builder.Services.AddOpenTelemetry()
        .WithTracing(traceBuilder => traceBuilder
            .AddSource(ActivitySourceName)
            .AddSource("RabbitMQ.Client.*"));
}
```

The same integration creates the connection, binds its settings from configuration, and adds health checks. Users opt out with `DisableTracing`. It registers no exporter and no resource, which stay in the application's `ServiceDefaults` project.

Not rejected. The integration already depends on the OpenTelemetry SDK, so the dependency stays out of Core, as in Decision point 1. It sets no SDK setup defaults, as in Decision point 2. Particular ships no Aspire client integration for NServiceBus today, so this decision does not create one. If one is built, it is the place to register the sources, with an opt-out flag like `DisableTracing`.

### Public constants for the source and meter names

MassTransit's approach: a call such as `AddSource(NServiceBusDiagnostics.SourceNames)`, with a type name to be chosen, instead of string literals. Not discussed when the decision was made; listed because a reader is likely to propose it. It needs no SDK dependency, removes typos, and makes a rename a compile error. A constant requires a reference to NServiceBus in the project that holds the OpenTelemetry configuration, and a constant cannot express the wildcard. It does not change the decision above and can be added in a minor version if users ask for it.
