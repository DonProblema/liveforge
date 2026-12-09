# Contributing

## Branching

Trunk-based with short-lived branches. `main` is always releasable and protected:
changes land only through pull requests with green CI.

| Prefix | Use |
|--------|-----|
| `feat/` | New capability (`feat/player-accounts`) |
| `fix/` | Bug fix |
| `chore/`, `ci/`, `docs/`, `test/`, `refactor/` | Everything else |

PRs are merged with a **merge commit** so the individual commits of each branch stay in history.

## Commits

[Conventional Commits](https://www.conventionalcommits.org/): `type(scope): summary`, imperative mood, ≤ 72 chars.
Common scopes: `accounts`, `leaderboards`, `scores`, `economy`, `realtime`, `infra`, `api`, `apphost`.

## AI-assisted development

Parts of this codebase were drafted with an AI coding assistant. Every change is reviewed, tested and
approved by the human maintainer before it is merged; the maintainer is accountable for everything in `main`.

## Local checks before opening a PR

```bash
dotnet format Liveforge.slnx --verify-no-changes
dotnet test --solution Liveforge.slnx
```
