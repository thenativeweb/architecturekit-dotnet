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

## Architecture

- Namespace dependencies are enforced by NsDepCop (`config.nsdepcop`). Respect the existing boundaries; change the configuration deliberately, never to wave through a violation.

## Testing

- Write tests with xUnit (v3) and assert with FluentAssertions (`.Should()`).
- Tests run against a real EventSourcingDB through Testcontainers and the shared setup in `EventSourcingKit.Utils`. Each test gets its own fresh container, so a test starts from a pristine, isolated database; do not reintroduce cross-test shared state.
