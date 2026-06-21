# Git

## Branches

- Use a separate branch; do not work in `main`.
- Use `kebab-case` to briefly describe what the branch is about (for example `update-nuget-dependencies`).

## Commits

- Use conventional commit messages.
- Use `feat`, `fix`, or `chore` as the only allowed prefixes.
- Start the message with a capital letter and end it with a period (for example `chore: Update NuGet dependencies.`).
- Make one logical change per commit.

## History

- Never force push.
- Never use `git push --force-with-lease` either.
- Never amend a commit that has already been pushed (that would require a force push); before pushing, amending is fine only to fix a typo in the commit message.
- Never rebase; always integrate changes by merging.

## Pull Requests

- Open a pull request only after `make qa` passes.
- Pushing a branch and opening a pull request are outward-facing steps; propose them and wait for an explicit go, rather than pushing or opening a pull request unprompted. Commit locally as the work progresses.
- Use the conventional-commit format for the pull request title (same prefixes and capitalization as commits).
- Describe in the pull request body what was changed and why.
