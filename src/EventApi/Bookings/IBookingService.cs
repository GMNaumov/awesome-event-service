namespace EventApi.Bookings;

public interface IBookingService
{
    Task<Booking> CreateAsync(Guid eventId, CancellationToken cancellationToken = default);
    Task<Booking?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Booking>> GetAllAsync(CancellationToken cancellationToken = default);
}
