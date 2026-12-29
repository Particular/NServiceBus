# Hidden public APIs

Applies to every change under `src/` that adds or edits a public type or member, or adds or removes `[EditorBrowsable(EditorBrowsableState.Never)]`.

## Hide only APIs that users should not call

Mark a public API with `[EditorBrowsable(EditorBrowsableState.Never)]` only when one of these applies:

- Only code that the generators and interceptors in `src/NServiceBus.Core.Analyzer` emit calls it.
- It is public only so that another NServiceBus assembly or a host can reach it, and calling it from application code is wrong.
- It is a member that NServiceBus manages on a type that users derive from or implement, such as the saga data properties.

Do not hide an API that users or component authors are meant to call, however advanced. If a page under `docs/` or another component tells readers to call an API, that API must not be hidden. Do not hide an API instead of marking it `[Obsolete]`.

The attribute affects only code completion for consumers of the package. It does not stop anyone from calling the API.

## Generated-code APIs follow a narrower contract

An API that only generated code calls is not part of the user contract. Its xmldoc says so in a `<remarks>` element, so reviewers can tell which contract applies without tracing callers:

```csharp
/// <remarks>Only code that the NServiceBus source generators emit calls this member. Do not call it directly.</remarks>
```

Assemblies compiled against an earlier minor version contain generated code that still calls the existing signatures. In a minor or patch release:

- Keep every existing signature working.
- Add a new member when the generator needs a different shape, and switch the generator to it.
- Do not mark the old member `[Obsolete]`, because no user calls it.

Remove or change these members only in a major release. No obsoletion cycle is needed.

Every other hidden API is a regular public API. The API approval test and the usual rules for breaking changes apply to it.
