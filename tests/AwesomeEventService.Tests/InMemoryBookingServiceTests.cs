using EventApi.Bookings;

namespace AwesomeEventService.Tests;

public class InMemoryBookingServiceTests
{
    [Fact]
    public async Task CreateAsync_InitializesAndStoresBooking()
    {
        var service = new InMemoryBookingService();
        var eventId = Guid.NewGuid();
        var before = DateTime.UtcNow;

        var booking = await service.CreateAsync(eventId);
        var after = DateTime.UtcNow;

        Assert.NotEqual(Guid.Empty, booking.Id);
        Assert.Equal(eventId, booking.EventId);
        Assert.Equal(BookingStatus.Pending, booking.Status);
        Assert.Equal(DateTimeKind.Utc, booking.CreatedAt.Kind);
        Assert.InRange(booking.CreatedAt, before, after);
        Assert.Null(booking.ProcessedAt);
        Assert.Equal(booking, await service.GetByIdAsync(booking.Id));
    }

    [Fact]
    public async Task CreateAsync_TwiceForSameEvent_StoresBookingsWithDistinctIds()
    {
        var service = new InMemoryBookingService();
        var eventId = Guid.NewGuid();

        var first = await service.CreateAsync(eventId);
        var second = await service.CreateAsync(eventId);
        var bookings = await service.GetAllAsync();

        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal(2, bookings.Count);
        Assert.Contains(first, bookings);
        Assert.Contains(second, bookings);
    }
}
