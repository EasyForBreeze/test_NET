using DataAccessLayer.Entities;

namespace WebApi.Services.Enrollments;

public static class BookingRules
{
    public static readonly TimeSpan FullRefundThreshold = TimeSpan.FromHours(2);

    public static bool HasStarted(Class scheduledClass, DateTime now)
    {
        return now >= scheduledClass.StartsAt;
    }

    public static bool IsPassValid(Pass pass, DateOnly today)
    {
        return pass.ValidUntil >= today;
    }

    // решение: если отказ подходит под несколько причин, сначала называем состояние занятия,
    // затем абонемента и только потом нехватку мест: так клиент видит причину, которую не
    // исправить повтором запроса.
    public static ServiceError? CheckClassOpen(Class scheduledClass, DateTime now)
    {
        if (scheduledClass.IsCancelled)
        {
            return ServiceError.Conflict(ConflictReasons.ClassCancelled);
        }

        if (HasStarted(scheduledClass, now))
        {
            return ServiceError.Conflict(ConflictReasons.ClassStarted);
        }

        return null;
    }

    public static ServiceError? CheckPassCanPay(Pass pass, int visits, DateOnly today)
    {
        if (!IsPassValid(pass, today))
        {
            return ServiceError.Conflict(ConflictReasons.PassExpired);
        }

        if (pass.RemainingVisits < visits)
        {
            return ServiceError.Conflict(ConflictReasons.PassExhausted);
        }

        return null;
    }

    public static bool FitsCapacity(Class scheduledClass, int bookedSeats, int requestedSeats)
    {
        return (long)bookedSeats + requestedSeats <= scheduledClass.Capacity;
    }

    public static int RefundOnCancel(Class scheduledClass, Enrollment enrollment, DateTime now)
    {
        if (scheduledClass.IsCancelled)
        {
            return enrollment.Seats;
        }

        return scheduledClass.StartsAt - now >= FullRefundThreshold ? enrollment.Seats : 0;
    }
}
