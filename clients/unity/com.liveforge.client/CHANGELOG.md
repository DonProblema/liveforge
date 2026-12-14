# Changelog

All notable changes to this package are documented here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and the package uses [Semantic Versioning](https://semver.org/).

## [0.1.0] - 2026-12-14

### Added

- `LiveforgeClient`: guest and email sign-in, account linking and automatic session renewal.
- Typed APIs for players, leaderboards, matches (signed results), store, wallet, inventory, rewards and presence.
- `LeaderboardFeed` and `LobbyFeed`: live leaderboards, overtaken notifications and the online count over a
  minimal SignalR client that also runs in WebGL builds.
- Unity glue: `UnityWebRequest` transport, `PlayerPrefs` session store, browser WebSockets for WebGL.
- Quick start sample.
