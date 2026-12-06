namespace CTMaster.Api.Services;

/// <summary>The documented booking rules, in one place.</summary>
public static class BookingRules
{
    /// <summary>
    /// FR-5: a member can cancel a pending or approved reservation until
    /// 48 hours before it starts (exactly 48 h is still allowed). After that,
    /// Student Life has started planning the setup, so cancelling is refused.
    /// </summary>
    public static readonly TimeSpan CancellationNotice = TimeSpan.FromHours(48);

    /// <summary>
    /// FR-4: two time slots overlap when each one starts before the other ends.
    /// Back-to-back slots (one ends at 10:00, the next starts at 10:00) do not overlap.
    /// </summary>
    public static bool Overlaps(DateTime startA, DateTime endA, DateTime startB, DateTime endB) =>
        startA < endB && startB < endA;
}
