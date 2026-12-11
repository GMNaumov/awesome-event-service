using EventApi.Events;
using EventApi.Events.Contracts;

namespace AwesomeEventService.Tests;

public class InMemoryEventServiceTests
{
    private static readonly DateTime StartAt = new(2026, 12, 1, 18, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task CreateAsync_ValidRequest_ReturnsAndStoresCreatedEvent()
    {
        var service = new InMemoryEventService();
        var request = CreateRequest();

        var result = await service.CreateAsync(request);

        var saved = Assert.IsType<EventWriteResult.Saved>(result);
        Assert.NotEqual(Guid.Empty, saved.Response.Id);
        AssertMatchesRequest(request, saved.Response);
        var storedEvent = Assert.Single((await service.GetAllAsync()).Items);
        Assert.Equal(saved.Response.Id, storedEvent.Id);
        AssertMatchesRequest(request, storedEvent);
    }

    [Fact]
    public async Task GetByIdAsync_ExistingId_ReturnsRequestedEvent()
    {
        var service = new InMemoryEventService();
        await CreateEventAsync(service, CreateRequest("Other event"));
        var request = CreateRequest();
        var created = await CreateEventAsync(service, request);

        var storedEvent = await service.GetByIdAsync(created.Id);

        Assert.NotNull(storedEvent);
        Assert.Equal(created.Id, storedEvent.Id);
        AssertMatchesRequest(request, storedEvent);
    }

    [Fact]
    public async Task GetAllAsync_NoEvents_ReturnsEmptyFirstPage()
    {
        var service = new InMemoryEventService();

        var result = await service.GetAllAsync();

        AssertPage(result, [], totalCount: 0, page: 1);
    }

    [Fact]
    public async Task GetAllAsync_WithoutFilters_ReturnsAllEventsOrderedByStartAtThenId()
    {
        var service = new InMemoryEventService();
        var later = await CreateEventAsync(service, CreateRequest("Later", dayOffset: 1));
        var first = await CreateEventAsync(service, CreateRequest("First"));
        var second = await CreateEventAsync(service, CreateRequest("Second"));
        var expectedIds = new[] { first.Id, second.Id }.Order().Append(later.Id).ToArray();

        var result = await service.GetAllAsync();

        AssertPage(result, expectedIds, totalCount: 3, page: 1);
        AssertMatchesRequest(CreateRequest("Later", dayOffset: 1), result.Items[2]);
    }

    [Fact]
    public async Task UpdateAsync_ExistingId_ReplacesFieldsAndPreservesId()
    {
        var service = new InMemoryEventService();
        var created = await CreateEventAsync(service, CreateRequest());
        var request = new EventRequest
        {
            Title = "ASP.NET Core meetup",
            Description = "Build a Minimal API",
            StartAt = StartAt.AddDays(1).ToLocalTime(),
            EndAt = StartAt.AddDays(1).AddHours(2).ToLocalTime()
        };

        var result = await service.UpdateAsync(created.Id, request);

        var saved = Assert.IsType<EventWriteResult.Saved>(result);
        Assert.Equal(created.Id, saved.Response.Id);
        AssertMatchesRequest(request, saved.Response);
        var storedEvent = await service.GetByIdAsync(created.Id);
        Assert.NotNull(storedEvent);
        AssertMatchesRequest(request, storedEvent);
        Assert.Single((await service.GetAllAsync()).Items);
    }

    [Fact]
    public async Task DeleteAsync_ExistingId_RemovesOnlyRequestedEvent()
    {
        var service = new InMemoryEventService();
        var created = await CreateEventAsync(service, CreateRequest());
        var other = await CreateEventAsync(service, CreateRequest("Other event"));

        var result = await service.DeleteAsync(created.Id);

        Assert.True(result);
        Assert.Null(await service.GetByIdAsync(created.Id));
        AssertPage(await service.GetAllAsync(), [other.Id], totalCount: 1, page: 1);
        Assert.False(await service.DeleteAsync(created.Id));
    }

    [Theory]
    [InlineData("MEET", true)]
    [InlineData("meetup", true)]
    [InlineData("", true)]
    [InlineData("no-such-event", false)]
    public async Task GetAllAsync_TitleFilter_MatchesSubstringIgnoringCase(string title, bool hasMatch)
    {
        var service = new InMemoryEventService();
        var created = await CreateEventAsync(service, CreateRequest());

        var result = await service.GetAllAsync(title: title);

        AssertPage(result, hasMatch ? [created.Id] : [], totalCount: hasMatch ? 1 : 0, page: 1);
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public async Task GetAllAsync_FromFilter_IncludesEventsStartingAtOrAfterBoundary(
        int secondsFromStart, bool hasMatch)
    {
        var service = new InMemoryEventService();
        var created = await CreateEventAsync(service, CreateRequest());

        var result = await service.GetAllAsync(from: StartAt.AddSeconds(secondsFromStart).ToLocalTime());

        AssertPage(result, hasMatch ? [created.Id] : [], totalCount: hasMatch ? 1 : 0, page: 1);
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    public async Task GetAllAsync_ToFilter_IncludesEventsEndingAtOrBeforeBoundary(
        int secondsFromEnd, bool hasMatch)
    {
        var service = new InMemoryEventService();
        var created = await CreateEventAsync(service, CreateRequest());

        var result = await service.GetAllAsync(to: StartAt.AddHours(1).AddSeconds(secondsFromEnd).ToLocalTime());

        AssertPage(result, hasMatch ? [created.Id] : [], totalCount: hasMatch ? 1 : 0, page: 1);
    }

    [Fact]
    public async Task GetAllAsync_CombinedFilters_RequiresTitleAndBothDateBounds()
    {
        var service = new InMemoryEventService();
        await CreateEventAsync(service, CreateRequest("C# meetup", dayOffset: -1));
        var matching = await CreateEventAsync(service, CreateRequest("C# meetup"));
        await CreateEventAsync(service, CreateRequest("Workshop"));
        await CreateEventAsync(service, CreateRequest("C# meetup", dayOffset: 1));

        var result = await service.GetAllAsync(title: "MEET", from: StartAt, to: StartAt.AddHours(1));

        AssertPage(result, [matching.Id], totalCount: 1, page: 1);
    }

    [Fact]
    public async Task GetAllAsync_DefaultPagination_ReturnsFirstTenEvents()
    {
        var service = new InMemoryEventService();
        var created = new List<EventResponse>();
        for (var day = 10; day >= 0; day--)
        {
            created.Add(await CreateEventAsync(service, CreateRequest(dayOffset: day)));
        }

        var result = await service.GetAllAsync();

        AssertPage(result, created.OrderBy(item => item.StartAt).Take(10).Select(item => item.Id).ToArray(),
            totalCount: 11, page: 1);
    }

    [Theory]
    [InlineData(1, 2, 0, 2)]
    [InlineData(2, 2, 2, 2)]
    [InlineData(3, 2, 4, 1)]
    [InlineData(4, 2, 5, 0)]
    [InlineData(int.MaxValue, int.MaxValue, 5, 0)]
    public async Task GetAllAsync_Pagination_ReturnsRequestedSliceAndTotalCount(
        int page, int pageSize, int offset, int count)
    {
        var service = new InMemoryEventService();
        var created = new List<EventResponse>();
        for (var day = 0; day < 5; day++)
        {
            created.Add(await CreateEventAsync(service, CreateRequest(dayOffset: day)));
        }

        var result = await service.GetAllAsync(page: page, pageSize: pageSize);

        AssertPage(result, created.Skip(offset).Take(count).Select(item => item.Id).ToArray(),
            totalCount: 5, page: page);
    }

    [Fact]
    public async Task GetAllAsync_FiltersAndPagination_PaginatesOnlyMatchingEvents()
    {
        var service = new InMemoryEventService();
        await CreateEventAsync(service, CreateRequest("C# meetup", dayOffset: -1));
        await CreateEventAsync(service, CreateRequest("Workshop"));
        await CreateEventAsync(service, CreateRequest("C# meetup", dayOffset: 1));
        var secondMatch = await CreateEventAsync(service, CreateRequest("C# meetup", dayOffset: 2));
        await CreateEventAsync(service, CreateRequest("C# meetup", dayOffset: 3));
        await CreateEventAsync(service, CreateRequest("C# meetup", dayOffset: 4));

        var result = await service.GetAllAsync(
            title: "MEET", from: StartAt, to: StartAt.AddDays(3).AddHours(1), page: 2, pageSize: 1);

        AssertPage(result, [secondMatch.Id], totalCount: 3, page: 2);
    }

    [Fact]
    public async Task GetByIdAsync_UnknownId_ReturnsNull()
    {
        var service = new InMemoryEventService();
        await CreateEventAsync(service, CreateRequest());

        var result = await service.GetByIdAsync(Guid.NewGuid());

        Assert.Null(result);
    }

    [Fact]
    public async Task UpdateAsync_UnknownId_ReturnsNotFoundWithoutChangingEvents()
    {
        var service = new InMemoryEventService();
        var request = CreateRequest();
        var created = await CreateEventAsync(service, request);
        var unknownId = Guid.NewGuid();

        var result = await service.UpdateAsync(unknownId, CreateRequest("Updated", dayOffset: 1));

        Assert.IsType<EventWriteResult.NotFound>(result);
        Assert.Null(await service.GetByIdAsync(unknownId));
        var storedEvent = Assert.Single((await service.GetAllAsync()).Items);
        Assert.Equal(created.Id, storedEvent.Id);
        AssertMatchesRequest(request, storedEvent);
    }

    public static TheoryData<EventRequest, string[]> InvalidRequests => new()
    {
        { new EventRequest(), [nameof(EventRequest.Title), nameof(EventRequest.StartAt), nameof(EventRequest.EndAt)] },
        { CreateRequest(null), [nameof(EventRequest.Title)] },
        { CreateRequest(""), [nameof(EventRequest.Title)] },
        { CreateRequest(" \t "), [nameof(EventRequest.Title)] },
        { new EventRequest { Title = "Meetup", EndAt = StartAt.AddHours(1) }, [nameof(EventRequest.StartAt)] },
        { new EventRequest { Title = "Meetup", StartAt = StartAt }, [nameof(EventRequest.EndAt)] },
        {
            new EventRequest
            {
                Title = "Meetup",
                StartAt = DateTime.SpecifyKind(StartAt, DateTimeKind.Unspecified),
                EndAt = StartAt.AddHours(1)
            },
            [nameof(EventRequest.StartAt)]
        },
        {
            new EventRequest
            {
                Title = "Meetup",
                StartAt = StartAt,
                EndAt = DateTime.SpecifyKind(StartAt.AddHours(1), DateTimeKind.Unspecified)
            },
            [nameof(EventRequest.EndAt)]
        },
        { new EventRequest { Title = "Meetup", StartAt = StartAt, EndAt = StartAt }, [nameof(EventRequest.EndAt)] },
        {
            new EventRequest { Title = "Meetup", StartAt = StartAt, EndAt = StartAt.AddHours(-1) },
            [nameof(EventRequest.EndAt)]
        },
        {
            new EventRequest { StartAt = StartAt, EndAt = StartAt.AddHours(-1) },
            [nameof(EventRequest.Title), nameof(EventRequest.EndAt)]
        }
    };

    [Theory]
    [MemberData(nameof(InvalidRequests))]
    public async Task CreateAsync_InvalidRequest_ReturnsFieldErrorsWithoutStoringEvent(
        EventRequest request, string[] expectedFields)
    {
        var service = new InMemoryEventService();

        var result = await service.CreateAsync(request);

        var invalid = Assert.IsType<EventWriteResult.Invalid>(result);
        Assert.Equal(expectedFields.Order(), invalid.Errors.Keys.Order());
        Assert.All(invalid.Errors.Values, errors =>
        {
            Assert.NotEmpty(errors);
            Assert.All(errors, error => Assert.False(string.IsNullOrWhiteSpace(error)));
        });
        AssertPage(await service.GetAllAsync(), [], totalCount: 0, page: 1);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    public async Task UpdateAsync_EndAtNotAfterStartAt_ReturnsErrorAndPreservesStoredEvent(int endHourOffset)
    {
        var service = new InMemoryEventService();
        var originalRequest = CreateRequest();
        var created = await CreateEventAsync(service, originalRequest);
        var request = new EventRequest
        {
            Title = "Rejected update",
            Description = "Must not be stored",
            StartAt = StartAt.AddDays(1),
            EndAt = StartAt.AddDays(1).AddHours(endHourOffset)
        };

        var result = await service.UpdateAsync(created.Id, request);

        var invalid = Assert.IsType<EventWriteResult.Invalid>(result);
        var error = Assert.Single(invalid.Errors);
        Assert.Equal(nameof(EventRequest.EndAt), error.Key);
        Assert.Equal("Дата окончания должна быть позже даты начала.", Assert.Single(error.Value));
        var storedEvent = await service.GetByIdAsync(created.Id);
        Assert.NotNull(storedEvent);
        AssertMatchesRequest(originalRequest, storedEvent);
        AssertPage(await service.GetAllAsync(), [created.Id], totalCount: 1, page: 1);
    }

    private static EventRequest CreateRequest(string? title = "C# meetup", int dayOffset = 0) => new()
    {
        Title = title,
        Description = "Meet other C# developers",
        StartAt = StartAt.AddDays(dayOffset),
        EndAt = StartAt.AddDays(dayOffset).AddHours(1)
    };

    private static async Task<EventResponse> CreateEventAsync(InMemoryEventService service, EventRequest request)
    {
        var result = await service.CreateAsync(request);
        return Assert.IsType<EventWriteResult.Saved>(result).Response;
    }

    private static void AssertMatchesRequest(EventRequest request, EventResponse response)
    {
        Assert.Equal(request.Title, response.Title);
        Assert.Equal(request.Description, response.Description);
        Assert.Equal(request.StartAt?.ToUniversalTime(), response.StartAt);
        Assert.Equal(request.EndAt?.ToUniversalTime(), response.EndAt);
        Assert.Equal(DateTimeKind.Utc, response.StartAt.Kind);
        Assert.Equal(DateTimeKind.Utc, response.EndAt.Kind);
    }

    private static void AssertPage(PaginatedResult result, Guid[] expectedIds, int totalCount, int page)
    {
        Assert.Equal(totalCount, result.TotalCount);
        Assert.Equal(page, result.Page);
        Assert.Equal(expectedIds.Length, result.Count);
        Assert.Equal(result.Items.Length, result.Count);
        Assert.Equal(expectedIds, result.Items.Select(item => item.Id).ToArray());
    }
}
