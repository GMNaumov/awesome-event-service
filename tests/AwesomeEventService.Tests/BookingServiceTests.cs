using EventApi.Bookings;
using EventApi.Events;
using EventApi.Events.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace AwesomeEventService.Tests;

public class BookingServiceTests
{
    private readonly BookingService bookings = new();
    private readonly InMemoryEventService events = new();

    [Fact]
    public async Task CreateBookingAsync_ExistingEvent_ReturnsPendingBooking()
    {
        var eventId = await CreateEventAsync();

        var booking = await bookings.CreateBookingAsync(eventId);

        Assert.NotEqual(Guid.Empty, booking.Id);
        Assert.Equal(eventId, booking.EventId);
        Assert.Equal(BookingStatus.Pending, booking.Status);
        Assert.Null(booking.ProcessedAt);
    }

    [Fact]
    public async Task CreateBookingAsync_SameEvent_ReturnsBookingsWithDistinctIds()
    {
        var eventId = await CreateEventAsync();

        var first = await bookings.CreateBookingAsync(eventId);
        var second = await bookings.CreateBookingAsync(eventId);

        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal(eventId, first.EventId);
        Assert.Equal(eventId, second.EventId);
    }

    [Fact]
    public async Task GetBookingByIdAsync_ExistingId_ReturnsMatchingBooking()
    {
        var eventId = await CreateEventAsync();
        var expected = await bookings.CreateBookingAsync(eventId);
        await bookings.CreateBookingAsync(eventId);

        var actual = await bookings.GetBookingByIdAsync(expected.Id);

        Assert.Equivalent(expected, actual, strict: true);
    }

    [Fact]
    public async Task GetBookingByIdAsync_AfterConfirmation_ReturnsConfirmedBooking()
    {
        var eventId = await CreateEventAsync();
        var created = await bookings.CreateBookingAsync(eventId);
        var pending = await bookings.GetBookingByIdAsync(created.Id);
        Assert.NotNull(pending);
        Assert.Equal(BookingStatus.Pending, pending.Status);

        await bookings.ConfirmPendingAsync(created.Id, CancellationToken.None);
        var confirmed = await bookings.GetBookingByIdAsync(created.Id);

        Assert.NotNull(confirmed);
        Assert.Equal(BookingStatus.Confirmed, confirmed.Status);
        Assert.Equal(created.Id, confirmed.Id);
        Assert.Equal(created.EventId, confirmed.EventId);
        Assert.Equal(created.CreatedAt, confirmed.CreatedAt);
        Assert.NotNull(confirmed.ProcessedAt);
        Assert.True(confirmed.ProcessedAt.Value >= confirmed.CreatedAt);
    }

    [Fact]
    public async Task GetBookingByIdAsync_UnknownId_ReturnsNull()
    {
        var eventId = await CreateEventAsync();
        await bookings.CreateBookingAsync(eventId);

        var booking = await bookings.GetBookingByIdAsync(Guid.NewGuid());

        Assert.Null(booking);
    }

    [Fact]
    public async Task BookingCreatedThroughInterfaceIsAvailableFromConcreteServiceInAnotherScope()
    {
        await using var factory = new EventApiFactory();
        using var createScope = factory.Services.CreateScope();
        var service = createScope.ServiceProvider.GetRequiredService<IBookingService>();
        var eventId = Guid.NewGuid();

        var booking = await service.CreateBookingAsync(eventId);

        using var readScope = factory.Services.CreateScope();
        var concreteService = readScope.ServiceProvider.GetRequiredService<BookingService>();
        Assert.Same(service, concreteService);
        Assert.Equal(eventId, booking.EventId);
        Assert.Equal(BookingStatus.Pending, booking.Status);
        Assert.Same(booking, await concreteService.GetBookingByIdAsync(booking.Id));
    }

    private async Task<Guid> CreateEventAsync()
    {
        var startAt = new DateTime(2026, 12, 1, 18, 0, 0, DateTimeKind.Utc);
        var result = await events.CreateAsync(new EventRequest
        {
            Title = "C# meetup",
            StartAt = startAt,
            EndAt = startAt.AddHours(1)
        });

        return Assert.IsType<EventWriteResult.Saved>(result).Response.Id;
    }
}
