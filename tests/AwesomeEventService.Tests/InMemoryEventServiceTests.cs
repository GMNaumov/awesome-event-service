using EventApi.Events;
using EventApi.Events.Contracts;

namespace AwesomeEventService.Tests;

public class InMemoryEventServiceTests
{
    [Fact]
    public async Task CreateAsync_ValidRequest_EventCanBeRetrievedById()
    {
        var service = new InMemoryEventService();
        var request = new EventRequest
        {
            Title = "C# meetup",
            Description = "Meet other C# developers",
            StartAt = new DateTime(2026, 12, 1, 18, 0, 0, DateTimeKind.Utc),
            EndAt = new DateTime(2026, 12, 1, 19, 0, 0, DateTimeKind.Utc)
        };

        var result = await service.CreateAsync(request);

        var saved = Assert.IsType<EventWriteResult.Saved>(result);
        Assert.NotEqual(Guid.Empty, saved.Response.Id);

        var storedEvent = await service.GetByIdAsync(saved.Response.Id);

        Assert.NotNull(storedEvent);
        Assert.Equal(saved.Response.Id, storedEvent.Id);
        Assert.Equal(request.Title, storedEvent.Title);
        Assert.Equal(request.Description, storedEvent.Description);
        Assert.Equal(request.StartAt, storedEvent.StartAt);
        Assert.Equal(request.EndAt, storedEvent.EndAt);
    }
}
