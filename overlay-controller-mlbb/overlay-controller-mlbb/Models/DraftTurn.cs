namespace MlbbOverlay.Models;

/// <summary>A single operator-controlled draft turn. Slot numbers are one-based.</summary>
public class DraftTurn
{
    public string Phase { get; set; } = "idle";
    public int Team { get; set; }
    public int[] Slots { get; set; } = [];
    public string Id { get; set; } = "";
    public int DurationMs { get; set; }
    public long? EndMs { get; set; }
    public int RemainingMs { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsActive => Phase is "ban" or "pick";

    public static DraftTurn Start(string phase, int team, int[] slots, int seconds)
    {
        var duration = Math.Clamp(seconds, 1, 3600) * 1000;
        return new DraftTurn
        {
            Phase = phase, Team = team, Slots = slots, Id = Guid.NewGuid().ToString("N"),
            DurationMs = duration, EndMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + duration
        };
    }

    public DraftTurn Copy() => (DraftTurn)MemberwiseClone();

    public void Normalize(int bans)
    {
        Slots = (Slots ?? []).Where(s => s >= 1 && s <= (Phase == "ban" ? bans : 5)).Distinct().ToArray();
        if (!IsActive || Team is not (1 or 2) || Slots.Length == 0)
        {
            Phase = Phase == "complete" ? "complete" : "idle";
            EndMs = null;
            return;
        }
        DurationMs = Math.Clamp(DurationMs, 1000, 3600000);
        RemainingMs = Math.Clamp(RemainingMs, 0, DurationMs);
    }

    public void ToggleClock()
    {
        if (!IsActive) return;
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (EndMs is long end)
        {
            RemainingMs = (int)Math.Clamp(end - now, 0L, DurationMs);
            EndMs = null;
        }
        else EndMs = now + RemainingMs;
    }

    // The suggested sequence uses the first three bans up front and any remaining bans after six picks.
    public static IEnumerable<(string Phase, bool Blue, int[] Slots)> Sequence(int bans)
    {
        var firstBans = Math.Min(bans, 3);
        for (var slot = 1; slot <= firstBans; slot++)
        {
            yield return ("ban", true, [slot]);
            yield return ("ban", false, [slot]);
        }
        yield return ("pick", true, [1]);
        yield return ("pick", false, [1, 2]);
        yield return ("pick", true, [2, 3]);
        yield return ("pick", false, [3]);
        for (var slot = firstBans + 1; slot <= bans; slot++)
        {
            yield return ("ban", false, [slot]);
            yield return ("ban", true, [slot]);
        }
        yield return ("pick", false, [4]);
        yield return ("pick", true, [4, 5]);
        yield return ("pick", false, [5]);
    }
}
