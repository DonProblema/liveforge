using System.Diagnostics.Metrics;
using Liveforge.Application.Leaderboards;

namespace Liveforge.Application.Presence;

public static class PresenceMetrics
{
    private static readonly Meter Meter = new(LeaderboardMetrics.MeterName);

    private static readonly Counter<long> Transitions = Meter.CreateCounter<long>(
        "liveforge.presence.transitions", description: "Players coming online or going offline, as seen by this instance.");

    private static readonly Counter<long> Failures = Meter.CreateCounter<long>(
        "liveforge.presence.failures", description: "Presence updates that could not reach Redis, by operation.");

    private static Func<int>? _localPlayers;

    static PresenceMetrics() =>
        Meter.CreateObservableGauge(
            "liveforge.presence.local_players", () => _localPlayers?.Invoke() ?? 0, description: "Players with a live connection to this instance.");

    public static void ObserveLocalPlayers(Func<int> count) => _localPlayers = count;

    public static void CameOnline(int count = 1) => Transitions.Add(count, new KeyValuePair<string, object?>("direction", "online"));

    public static void WentOffline(int count = 1) => Transitions.Add(count, new KeyValuePair<string, object?>("direction", "offline"));

    public static void Failure(string operation) => Failures.Add(1, new KeyValuePair<string, object?>("operation", operation));
}
