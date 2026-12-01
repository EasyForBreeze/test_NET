namespace WebApi.Services;

public static class ConflictReasons
{
    public const string CapacityExceeded = "capacity-exceeded";

    public const string PassExhausted = "pass-exhausted";

    public const string PassExpired = "pass-expired";

    public const string ClassStarted = "class-started";

    public const string ClassCancelled = "class-cancelled";

    public const string EnrollmentCancelled = "enrollment-cancelled";

    public const string SeatsAvailable = "seats-available";

    public const string AlreadyWaiting = "already-waiting";

    public const string IdempotencyKeyReused = "idempotency-key-reused";

    public const string WaitlistPromoted = "waitlist-promoted";

    public const string SeatsExceedCapacity = "seats-exceed-capacity";
}
