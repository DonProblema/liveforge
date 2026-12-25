namespace Liveforge.Domain.Matchmaking;

/// <param name="TicketId">Identifies this search. A player who cancels and searches again has another one.</param>
public sealed record WaitingPlayer(Guid TicketId, Guid PlayerId, int Rating, DateTimeOffset QueuedAt);

/// <summary>
/// How far from their own level a player accepts an opponent. It starts narrow, for a fair match, and widens while
/// they wait, for any match, up to a gap where the result would be decided beforehand.
/// </summary>
public sealed record RatingWindow(int Initial, int GrowthPerSecond, int Max)
{
    public int After(TimeSpan waited) =>
        (int)Math.Min(Max, Initial + GrowthPerSecond * Math.Floor(Math.Max(0, waited.TotalSeconds)));
}

public sealed record Pair(WaitingPlayer First, WaitingPlayer Second)
{
    public int RatingGap => Math.Abs(First.Rating - Second.Rating);
}

/// <summary>
/// Pairs a queue. Whoever has waited longest chooses first, and gets the closest opponent whose window also accepts
/// them: a player who just arrived is never dragged into an uneven match because the other side got impatient.
/// </summary>
public static class Pairing
{
    public static IReadOnlyList<Pair> Match(IEnumerable<WaitingPlayer> waiting, RatingWindow window, DateTimeOffset now)
    {
        var byRating = waiting.OrderBy(p => p.Rating).ToArray();
        var windows = Array.ConvertAll(byRating, p => window.After(now - p.QueuedAt));
        var taken = new bool[byRating.Length];
        var pairs = new List<Pair>();

        foreach (var seeker in Enumerable.Range(0, byRating.Length).OrderBy(i => byRating[i].QueuedAt))
        {
            if (taken[seeker])
            {
                continue;
            }

            // Sorted by rating, so walking away from the seeker only gets further: stop at the window or the best so far.
            var best = -1;
            var bestGap = windows[seeker];
            Search(-1);
            Search(+1);

            if (best >= 0)
            {
                taken[seeker] = taken[best] = true;
                pairs.Add(new Pair(byRating[seeker], byRating[best]));
            }

            void Search(int step)
            {
                for (var i = seeker + step; i >= 0 && i < byRating.Length; i += step)
                {
                    var gap = Math.Abs(byRating[i].Rating - byRating[seeker].Rating);
                    if (gap > bestGap)
                    {
                        return;
                    }

                    var isBetter = best < 0 || gap < bestGap || byRating[i].QueuedAt < byRating[best].QueuedAt;
                    if (!taken[i] && gap <= windows[i] && isBetter)
                    {
                        best = i;
                        bestGap = gap;
                    }
                }
            }
        }

        return pairs;
    }
}
