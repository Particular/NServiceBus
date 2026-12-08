# Traces and metrics have their own SemVer versions, independent of the package version

**Date:** 2022-06-10
**Pull request:** [Particular/Platform#280](https://github.com/Particular/Platform/pull/280) (RFC, merged 2022-06-30); [#7959](https://github.com/Particular/NServiceBus/pull/7959) (`ActivitySource` version `1.0.0` under v11); [#8086](https://github.com/Particular/NServiceBus/pull/8086) (one version increase per release)
**Related:**

- [2026-07-06 handler and recoverability spans come from their own ActivitySources](2026-07-06-activity-source-per-concern.md) gives each source its own version string
- [2026-10-02 single switch for the v11 behaviors](2026-10-02-single-switch-for-v11-opentelemetry-behaviors.md) selects the version that the sources and the meter report

## Context

An `ActivitySource` and a `Meter` have a version. OpenTelemetry exports it as the version of the instrumentation scope. Tools can show it, and queries, dashboards and alerts can select on it.

Constraints from the RFC (Particular/Platform#280):

- **Users build queries and automation on the telemetry.** For a middleware framework, every change to traces or metrics must be explicit. A change to a span name or a tag can break a query without an error.
- **The package version does not describe the telemetry.** A major release of NServiceBus can leave the telemetry unchanged. A breaking change to the telemetry can be necessary without a major release.
- **The ecosystem was not stable in 2022.** The OpenTelemetry messaging conventions were experimental. Most telemetry packages were prereleases. The team expected changes that it could not predict.

## Decision

1. **Telemetry has its own version.** The version is set where the `ActivitySource` or the `Meter` is created. It does not follow the NServiceBus package version.
2. **The version follows SemVer for the telemetry only.** A breaking change to the telemetry can ship in any NServiceBus release, also in a patch release.
3. **Telemetry starts as a prerelease at `0.1.0`.** The term is _prerelease_, not _Preview_. Traces and metrics can change significantly in a `0.x` version, without compatibility guarantees. The RFC states that the version becomes `1.0.0` when the team deems the telemetry ready for a v1.
4. **The version increases at most once per release, relative to the last stable release** (#8086). Many changes between two stable releases give one increase. Prereleases carry no guarantee.

## Consequences

- Current versions, checked in `ActivitySources` and `PipelineMetrics` (pre-v11 values in `LegacyMeter`, `obsoletes-v10.cs`):

  | Telemetry | Pre-v11 behavior | v11 behavior (`V11BehaviorSwitch`) |
  |---|---|---|
  | `NServiceBus.Core`, `.Handler`, `.Recoverability` sources | `0.1.0` | `1.0.0` |
  | Meter | `NServiceBus.Core.Pipeline.Incoming` `0.3.0` | `NServiceBus.Core` `1.0.0` |

  The code comment on `ActivitySources.PreV11Version` gives the reason for two versions: a consumer can tell the two tag and span-name sets apart. The `1.0.0` versions are the v11 versions. No ADR or code comment on this branch says that `1.0.0` adds compatibility guarantees beyond the RFC text in decision 3.
- The pre-v11 meter shows rule 4. The last stable release, 10.2.11, reports `0.2.0`. #7841 and #7898 each increased the version, to `0.4.0` in total. No stable release shipped between them. #8086 sets `0.3.0`. Accepted: prerelease 10.3.0-alpha.4 shipped `0.4.0`, and later builds report `0.3.0`. Prereleases carry no guarantee, so this decrease breaks no promise.
- Users must check two version numbers: the package and the telemetry. The Platform text names this risk. Accepted; the scope version is visible in the exported data.
- A `0.x` version can make users careful to adopt the telemetry. The RFC accepted this because most telemetry packages were prereleases at that time.
- A breaking telemetry change can reach users in any release. Mitigation: the version increase signals it. For the v11 changes, the `NServiceBus.Core.OpenTelemetry.UseV11Behavior` switch lets users adopt them on v10.
- In 9.0 the meter was `NServiceBus.Core` at `0.1.0`. 9.1 renamed it to `NServiceBus.Core.Pipeline.Incoming` at `0.2.0`. The v11 meter uses the name `NServiceBus.Core` again, at `1.0.0`. A query that selects on the name only can mix 9.0 and v11 data. The version tells them apart.

## Alternative approaches

From the RFC (Particular/Platform#280):

### Start at `1.0.0`

Release the telemetry as stable from the start. Rejected: the observability community released mostly prereleases. A `0.x` version gives room to change traces without the full SemVer process.

### Use the NServiceBus.Core version

Align the telemetry version with the package after the first stable release. Rejected: each major of Core then signals a breaking telemetry change, also when there is none. A breaking telemetry change then needs a major of Core.

### No version

Do not version the `ActivitySource` and `Meter` objects. Rejected: users then cannot see structural changes in their traces and metrics that can break their queries and automation.
