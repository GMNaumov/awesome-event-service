namespace EventApi.Bookings;

internal sealed class BookingBackgroundService(BookingService bookings) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            var pendingBookings = await bookings.GetPendingAsync(stoppingToken);
            foreach (var booking in pendingBookings)
            {
                await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
                await bookings.ConfirmPendingAsync(booking.Id, stoppingToken);
            }
        }
    }
}
