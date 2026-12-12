using System.Diagnostics.Metrics;
using Liveforge.Application.Leaderboards;

namespace Liveforge.Api.Realtime;

/// <summary>Live notification metrics, on the Liveforge meter exported through OpenTelemetry.</summary>
internal static class RealtimeMetrics
{
    private static readonly Meter Meter = new(LeaderboardMetrics.MeterName);

    private static readonly Counter<long> Sent = Meter.CreateCounter<long>(
        "liveforge.realtime.messages_sent", description: "Messages pushed to clients, by type.");

    private static readonly Counter<long> Dropped = Meter.CreateCounter<long>(
        "liveforge.realtime.events_dropped", description: "Leaderboard events dropped because notifications fell behind.");

    private static readonly Counter<long> Failed = Meter.CreateCounter<long>(
        "liveforge.realtime.failures", description: "Notifications that could not be sent (e.g. backplane unavailable).");

    public static void MessageSent(string type) => Sent.Add(1, new KeyValuePair<string, object?>("type", type));

    public static void EventDropped() => Dropped.Add(1);

    public static void Failure(string type) => Failed.Add(1, new KeyValuePair<string, object?>("type", type));
}
