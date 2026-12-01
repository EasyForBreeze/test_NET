using DataAccessLayer.UnitOfWork;
using WebApi.Contracts;
using WebApi.Contracts.Enrollments;

namespace WebApi.Services.Enrollments;

// решение: карточка читается из базы одним запросом, без кэша. Бронь и абонемент после операций
// API обязаны быть актуальными, поэтому их всё равно пришлось бы читать из базы, а кэшировать
// остаётся только занятие — и обращение к Redis стоит столько же, сколько сэкономленный JOIN.
public sealed class EnrollmentCardService
{
    private readonly IUnitOfWork _unitOfWork;

    public EnrollmentCardService(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    public async Task<ServiceResult<EnrollmentCardResponse>> GetAsync(
        long userId,
        long enrollmentId,
        CancellationToken ct)
    {
        var row = await _unitOfWork.Enrollment.GetCardAsync(enrollmentId, userId, ct);

        if (row is null)
        {
            return ServiceError.NotFound;
        }

        return ServiceResult<EnrollmentCardResponse>.Success(new EnrollmentCardResponse
        {
            Id = row.Id,
            Status = row.Status,
            Seats = row.Seats,
            CreatedAt = row.CreatedAt,
            Class = new EnrollmentClassResponse
            {
                Id = row.ClassId,
                Title = row.ClassTitle,
                StartsAt = row.ClassStartsAt,
                DurationMinutes = row.ClassDurationMinutes,
                IsCancelled = row.ClassIsCancelled,
                Room = new RoomResponse
                {
                    Id = row.RoomId,
                    Name = row.RoomName
                }
            },
            Pass = new PassStateResponse
            {
                RemainingVisits = row.PassRemainingVisits,
                ValidUntil = row.PassValidUntil
            }
        });
    }
}
