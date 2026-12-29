# Public wording

Applies to every change under `src/` that adds or edits text a user of the NuGet packages can see.

## Write "NServiceBus", not "Core", in public text

Refer to the `NServiceBus.Core` component as "NServiceBus" in exception messages, log messages, startup diagnostics, and xmldoc comments.

Users reference the `NServiceBus` package and do not know "Core" as a component name.

"Core" is allowed in regular code comments and in constants that contain the name `NServiceBus.Core`, such as the OpenTelemetry `ActivitySource` and meter names and `AppContext` switch names.
