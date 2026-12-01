namespace WebApi.Contracts;

public sealed class RoomResponse
{
    public long Id { get; init; }

    public string Name { get; init; } = null!;
}
