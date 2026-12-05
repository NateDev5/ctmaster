namespace CTMaster.Api.Models;

/// <summary>
/// Life cycle of a reservation request:
/// Pending → Approved or Rejected (by an admin), and Pending/Approved → Cancelled (by the owner).
/// </summary>
public enum ReservationStatus
{
    Pending = 0,
    Approved = 1,
    Rejected = 2,
    Cancelled = 3
}
