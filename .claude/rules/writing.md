---
paths:
  - "documentation/**"
---

# Writing

Rules for English prose in the documentation under `documentation/`. These build on the formatting rules in `markdown.md`.

## Language and Voice

- Write in English.
- Address the reader directly as "you".
- Contractions are fine (don't, can't, it's); they keep the tone approachable.

## Terminology

- "Event Sourcing": always two words, both capitalized.
- "CQRS": always uppercase.
- "Domain-Driven Design": hyphenated, each word capitalized.
- "Event Storming": always two words, both capitalized.
- SQL keywords: uppercase and wrapped in backticks, for example `SELECT`, `INSERT`, `UPDATE`, `DELETE`, `ALTER TABLE`.
- Event type names: wrapped in backticks; kebab-case in technical or code context (`book-borrowed`), PascalCase in conceptual prose (`BookBorrowed`).

## Prose and Formatting

- Keep paragraphs short, about two to four sentences.
- Explain a technical term briefly on first use, except very common ones such as Event Sourcing or CQRS.
- Bold the central, load-bearing statements so they stand out.
- Aim for roughly 20 percent of the text in bold.
- Write links in bold: `**[text](url)**`.
- For internal links, use absolute paths without the domain and keep the `.md` extension, for example `/getting-started/installing-eventsourcingkit.md`. Place them organically in the text, not bundled at the end.
- When the documentation names an external product or library (for example the EventSourcingDB client SDK on NuGet, MediatR, or MassTransit), link its first mention on each page to its official page.
- For an inserted clause, use a spaced en-dash (U+2013), not an em-dash (U+2014). Do not over-apply this: the plain ASCII hyphen (U+002D) stays in compound words, kebab-case identifiers, CLI flags, YAML sequences, and YAML's `---` document separator; never replace those with en-dashes.
- Avoid generic closing headings such as "Summary", "Conclusion", "Where to Go From Here", or "Final Thoughts"; use a content-specific heading instead.
- Include a code example only when it adds value; do not add code that carries no weight.
