namespace DataAccessLayer.Models;

public sealed record ScheduleFilter(
    DateTime FromInclusive,
    DateTime ToExclusive,
    long? RoomId,
    ScheduleCursor? After,
    int Take);

public sealed record ScheduleCursor(DateTime StartsAt, long ClassId);
