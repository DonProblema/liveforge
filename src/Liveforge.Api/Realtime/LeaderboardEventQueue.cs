using System.Threading.Channels;
using Liveforge.Application.Abstractions.Realtime;
using Microsoft.Extensions.Options;

namespace Liveforge.Api.Realtime;

/// <summary>
/// Hands leaderboard events from score submissions to <see cref="LeaderboardNotifier"/> without waiting for it.
/// Bounded: if notifications fall behind, new events are dropped and counted rather than letting memory grow or
/// slowing down submissions. A missed "overtaken" message is acceptable; a slow score submission is not.
/// </summary>
internal sealed class LeaderboardEventQueue(IOptions<RealtimeOptions> options) : ILeaderboardEvents
{
    private readonly Channel<PersonalBestRecorded> _channel = Channel.CreateBounded<PersonalBestRecorded>(
        new BoundedChannelOptions(options.Value.QueueCapacity)
        {
            FullMode = BoundedChannelFullMode.Wait, // with TryWrite: refuse when full, so drops can be counted
            SingleReader = true,
            SingleWriter = false,
        });

    public ChannelReader<PersonalBestRecorded> Reader => _channel.Reader;

    public void PersonalBestRecorded(PersonalBestRecorded recorded)
    {
        if (!_channel.Writer.TryWrite(recorded))
        {
            RealtimeMetrics.EventDropped();
        }
    }
}
