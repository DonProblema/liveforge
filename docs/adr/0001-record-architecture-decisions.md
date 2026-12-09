# 0001. Record architecture decisions

- **Status:** Accepted
- **Date:** 2026-12-09

## Context

Liveforge makes a number of non-obvious trade-offs (consistency vs. latency, what to trust from a game client,
how to keep a virtual economy correct under concurrency). Those trade-offs need to be explainable to reviewers and
future contributors without reading the whole codebase.

## Decision

Record every significant decision as an ADR in `docs/adr`, numbered sequentially, and link it from the PR that
implements it.

## Consequences

- Reviewers can evaluate a decision on its own merits, separately from the code.
- Superseded decisions remain visible, so the history of *why* is preserved.
