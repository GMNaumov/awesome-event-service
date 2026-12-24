using EventApi.Bookings;
using Microsoft.Extensions.DependencyInjection;

namespace AwesomeEventService.Tests;

public class BookingServiceTests
{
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
        Assert.Null(await service.GetBookingByIdAsync(Guid.NewGuid()));
    }
}
