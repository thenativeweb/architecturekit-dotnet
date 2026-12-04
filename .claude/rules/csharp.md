---
paths:
  - "**/*.cs"
---

# C#

## Language

- Stick to idiomatic, modern C#. Use file-scoped namespaces and primary constructors.
- Keep nullable reference types enabled; express absence with nullable types and handle it, rather than silencing the compiler.

## Type Safety

- Do not override the compiler or analyzers. The null-forgiving operator (`!`), `#pragma warning disable`, and suppressing analyzer diagnostics are forbidden except in rare, well-justified cases. When unavoidable, keep the override as narrow as possible and add a comment explaining why.
- Fix the types instead of silencing a warning. Do not relax `.editorconfig`, `<Nullable>`, `EnforceCodeStyleInBuild`, or the analyzer settings to make code build.

## Async

- In library code, `ConfigureAwait(false)` is mandatory on every awaited task; CA2007 is treated as an error. Do not await without it.

## Testing

- Write tests with xUnit (v3) and assert with xUnit's own `Assert`.
- Tests that need a database run against a real EventSourcingDB through Testcontainers. They may share one database, as long as every test works on subjects and event types of its own, so that no test depends on the data of another one.
