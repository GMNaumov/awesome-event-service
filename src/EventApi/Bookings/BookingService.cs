namespace EventApi.Bookings;

public class BookingService : IBookingService
{
    private readonly Dictionary<Guid, Booking> bookings = new();
    private readonly Lock sync = new();

    public Task<Booking> CreateBookingAsync(Guid eventId) => CreateAsync(eventId);

    public Task<Booking?> GetBookingByIdAsync(Guid bookingId) => GetByIdAsync(bookingId);

    public Task<Booking> CreateAsync(Guid eventId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (eventId == Guid.Empty)
        {
            throw new ArgumentException("Event ID must not be empty.", nameof(eventId));
        }

        var booking = new Booking
        {
            Id = Guid.NewGuid(),
            EventId = eventId,
            Status = BookingStatus.Pending,
            CreatedAt = DateTime.UtcNow
        };

        lock (sync)
        {
            bookings.Add(booking.Id, booking);
        }

        return Task.FromResult(booking);
    }

    public Task<Booking?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (sync)
        {
            return Task.FromResult(bookings.GetValueOrDefault(id));
        }
    }

    public Task<IReadOnlyList<Booking>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (sync)
        {
            return Task.FromResult<IReadOnlyList<Booking>>(bookings.Values.ToArray());
        }
    }

    internal Task<IReadOnlyList<Booking>> GetPendingAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (sync)
        {
            return Task.FromResult<IReadOnlyList<Booking>>(bookings.Values
                .Where(booking => booking.Status == BookingStatus.Pending)
                .ToArray());
        }
    }

    internal Task ConfirmPendingAsync(Guid id, CancellationToken cancellationToken)
    {
        lock (sync)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (bookings.TryGetValue(id, out var booking) && booking.Status == BookingStatus.Pending)
            {
                bookings[id] = new Booking
                {
                    Id = booking.Id,
                    EventId = booking.EventId,
                    CreatedAt = booking.CreatedAt,
                    Status = BookingStatus.Confirmed,
                    ProcessedAt = DateTime.UtcNow
                };
            }
        }

        return Task.CompletedTask;
    }
}
