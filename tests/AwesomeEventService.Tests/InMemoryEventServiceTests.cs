using FluentAssertions;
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
        var page = await service.GetAllAsync();

        var saved = result.Should().BeOfType<EventWriteResult.Saved>().Which;
        saved.Response.Id.Should().NotBeEmpty();
        AssertMatchesRequest(request, saved.Response);
        var storedEvent = page.Items.Should().ContainSingle().Which;
        storedEvent.Id.Should().Be(saved.Response.Id);
        AssertMatchesRequest(request, storedEvent!);
    }

    [Fact]
    public async Task GetByIdAsync_ExistingId_ReturnsRequestedEvent()
    {
        var service = new InMemoryEventService();
        await CreateEventAsync(service, CreateRequest("Other event"));
        var request = CreateRequest();
        var created = await CreateEventAsync(service, request);

        var storedEvent = await service.GetByIdAsync(created.Id);

        storedEvent.Should().NotBeNull();
        storedEvent!.Id.Should().Be(created.Id);
        AssertMatchesRequest(request, storedEvent!);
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
            StartAt = StartAt.AddDays(1),
            EndAt = StartAt.AddDays(1).AddHours(2)
        };

        var result = await service.UpdateAsync(created.Id, request);
        var storedEvent = await service.GetByIdAsync(created.Id);
        var page = await service.GetAllAsync();

        var saved = result.Should().BeOfType<EventWriteResult.Saved>().Which;
        saved.Response.Id.Should().Be(created.Id);
        AssertMatchesRequest(request, saved.Response);
        storedEvent.Should().NotBeNull();
        AssertMatchesRequest(request, storedEvent!);
        AssertPage(page, [created.Id], totalCount: 1, page: 1);
    }

    [Fact]
    public async Task DeleteAsync_ExistingId_RemovesOnlyRequestedEvent()
    {
        var service = new InMemoryEventService();
        var created = await CreateEventAsync(service, CreateRequest());
        var other = await CreateEventAsync(service, CreateRequest("Other event"));

        var result = await service.DeleteAsync(created.Id);
        var deletedEvent = await service.GetByIdAsync(created.Id);
        var page = await service.GetAllAsync();

        result.Should().BeTrue();
        deletedEvent.Should().BeNull();
        AssertPage(page, [other.Id], totalCount: 1, page: 1);
    }

    [Fact]
    public async Task DeleteAsync_PreviouslyDeletedId_ReturnsFalseWithoutChangingOtherEvents()
    {
        var service = new InMemoryEventService();
        var created = await CreateEventAsync(service, CreateRequest());
        var other = await CreateEventAsync(service, CreateRequest("Other event"));
        await service.DeleteAsync(created.Id);

        var result = await service.DeleteAsync(created.Id);
        var page = await service.GetAllAsync();

        result.Should().BeFalse();
        AssertPage(page, [other.Id], totalCount: 1, page: 1);
    }

    [Theory]
    [InlineData("MEET", true)]
    [InlineData("meetup", true)]
    [InlineData("", true)]
    [InlineData(null, true)]
    [InlineData(" ", true)]
    [InlineData("  ", false)]
    [InlineData("\t", false)]
    [InlineData("no-such-event", false)]
    public async Task GetAllAsync_TitleFilter_MatchesSubstringIgnoringCase(string? title, bool hasMatch)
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
        int ticksFromStart, bool hasMatch)
    {
        var service = new InMemoryEventService();
        var created = await CreateEventAsync(service, CreateRequest());

        var result = await service.GetAllAsync(from: StartAt.AddTicks(ticksFromStart));

        AssertPage(result, hasMatch ? [created.Id] : [], totalCount: hasMatch ? 1 : 0, page: 1);
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    public async Task GetAllAsync_ToFilter_IncludesEventsEndingAtOrBeforeBoundary(
        int ticksFromEnd, bool hasMatch)
    {
        var service = new InMemoryEventService();
        var created = await CreateEventAsync(service, CreateRequest());

        var result = await service.GetAllAsync(to: StartAt.AddHours(1).AddTicks(ticksFromEnd));

        AssertPage(result, hasMatch ? [created.Id] : [], totalCount: hasMatch ? 1 : 0, page: 1);
    }

    [Fact]
    public async Task GetAllAsync_TitleAndFromFilters_RequiresBothAndDoesNotLimitEndDate()
    {
        var service = new InMemoryEventService();
        await CreateEventAsync(service, CreateRequest("C# meetup", dayOffset: -1));
        var boundaryMatch = await CreateEventAsync(service, CreateRequest("C# meetup"));
        await CreateEventAsync(service, CreateRequest("Workshop"));
        var laterMatch = await CreateEventAsync(service, CreateRequest("C# meetup", dayOffset: 1));

        var result = await service.GetAllAsync(title: "MEET", from: StartAt);

        AssertPage(result, [boundaryMatch.Id, laterMatch.Id], totalCount: 2, page: 1);
    }

    [Fact]
    public async Task GetAllAsync_TitleAndToFilters_RequiresBothAndDoesNotLimitStartDate()
    {
        var service = new InMemoryEventService();
        var earlierMatch = await CreateEventAsync(service, CreateRequest("C# meetup", dayOffset: -1));
        var boundaryMatch = await CreateEventAsync(service, CreateRequest("C# meetup"));
        await CreateEventAsync(service, CreateRequest("Workshop"));
        await CreateEventAsync(service, CreateRequest("C# meetup", dayOffset: 1));

        var result = await service.GetAllAsync(title: "MEET", to: StartAt.AddHours(1));

        AssertPage(result, [earlierMatch.Id, boundaryMatch.Id], totalCount: 2, page: 1);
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

        result.Should().BeNull();
    }

    [Fact]
    public async Task UpdateAsync_UnknownId_ReturnsNotFoundWithoutChangingEvents()
    {
        var service = new InMemoryEventService();
        var request = CreateRequest();
        var created = await CreateEventAsync(service, request);
        var unknownId = Guid.NewGuid();

        var result = await service.UpdateAsync(unknownId, CreateRequest("Updated", dayOffset: 1));
        var unknownEvent = await service.GetByIdAsync(unknownId);
        var page = await service.GetAllAsync();

        result.Should().BeOfType<EventWriteResult.NotFound>();
        unknownEvent.Should().BeNull();
        var storedEvent = page.Items.Should().ContainSingle().Which;
        storedEvent!.Id.Should().Be(created.Id);
        AssertMatchesRequest(request, storedEvent!);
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
        var page = await service.GetAllAsync();

        var invalid = result.Should().BeOfType<EventWriteResult.Invalid>().Which;
        invalid.Errors.Keys.Should().BeEquivalentTo(expectedFields);
        invalid.Errors.Values.Should().OnlyContain(errors => errors.Length > 0);
        invalid.Errors.Values.SelectMany(errors => errors).Should()
            .OnlyContain(error => !string.IsNullOrWhiteSpace(error));
        AssertPage(page, [], totalCount: 0, page: 1);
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
        var storedEvent = await service.GetByIdAsync(created.Id);
        var page = await service.GetAllAsync();

        var invalid = result.Should().BeOfType<EventWriteResult.Invalid>().Which;
        var error = invalid.Errors.Should().ContainSingle().Which;
        error.Key.Should().Be(nameof(EventRequest.EndAt));
        error.Value.Should().ContainSingle().Which.Should().Be("Дата окончания должна быть позже даты начала.");
        storedEvent.Should().NotBeNull();
        AssertMatchesRequest(originalRequest, storedEvent!);
        AssertPage(page, [created.Id], totalCount: 1, page: 1);
    }

    public static TheoryData<DateTime, DateTime> ValidDateRanges => new()
    {
        { DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc),
            DateTime.SpecifyKind(DateTime.MinValue.AddTicks(1), DateTimeKind.Utc) },
        { DateTime.SpecifyKind(DateTime.MaxValue.AddTicks(-1), DateTimeKind.Utc),
            DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc) },
        { DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc),
            DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc) },
        { new DateTime(2028, 2, 29, 23, 59, 59, DateTimeKind.Utc),
            new DateTime(2028, 3, 1, 0, 0, 0, DateTimeKind.Utc) },
        { StartAt, StartAt.AddTicks(1) }
    };

    [Theory]
    [MemberData(nameof(ValidDateRanges))]
    public async Task CreateAsync_BoundaryDates_ReturnsAndStoresDates(DateTime startAt, DateTime endAt)
    {
        var service = new InMemoryEventService();
        var request = new EventRequest { Title = "Boundary event", StartAt = startAt, EndAt = endAt };

        var result = await service.CreateAsync(request);
        var page = await service.GetAllAsync();

        var saved = result.Should().BeOfType<EventWriteResult.Saved>().Which.Response;
        saved.Id.Should().NotBeEmpty();
        AssertMatchesRequest(request, saved);
        AssertPage(page, [saved.Id], totalCount: 1, page: 1);
        page.Items.Should().ContainSingle().Which.Should().BeEquivalentTo(saved);
    }

    [Theory]
    [MemberData(nameof(ValidDateRanges))]
    public async Task UpdateAsync_BoundaryDates_ReturnsAndStoresDatesWithOriginalId(DateTime startAt, DateTime endAt)
    {
        var service = new InMemoryEventService();
        var existing = await CreateEventAsync(service, CreateRequest());
        var request = new EventRequest { Title = "Boundary event", StartAt = startAt, EndAt = endAt };

        var result = await service.UpdateAsync(existing.Id, request);
        var storedEvent = await service.GetByIdAsync(existing.Id);
        var page = await service.GetAllAsync();

        var updated = result.Should().BeOfType<EventWriteResult.Saved>().Which.Response;
        updated.Id.Should().Be(existing.Id);
        AssertMatchesRequest(request, updated);
        storedEvent.Should().BeEquivalentTo(updated);
        AssertPage(page, [existing.Id], totalCount: 1, page: 1);
    }

    [Theory]
    [MemberData(nameof(ValidDateRanges))]
    public async Task GetAllAsync_BoundaryDates_IncludesEventOnBothBounds(DateTime startAt, DateTime endAt)
    {
        var service = new InMemoryEventService();
        var request = new EventRequest { Title = "Boundary event", StartAt = startAt, EndAt = endAt };
        var created = await CreateEventAsync(service, request);

        var result = await service.GetAllAsync(from: startAt, to: endAt);

        AssertPage(result, [created.Id], totalCount: 1, page: 1);
        AssertMatchesRequest(request, result.Items[0]);
    }

    [Fact]
    public async Task GetAllAsync_ReversedDateRange_ReturnsEmptyPage()
    {
        var service = new InMemoryEventService();
        await CreateEventAsync(service, CreateRequest());

        var result = await service.GetAllAsync(from: StartAt.AddHours(1), to: StartAt);

        AssertPage(result, [], totalCount: 0, page: 1);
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
        return result.Should().BeOfType<EventWriteResult.Saved>().Which.Response;
    }

    private static void AssertMatchesRequest(EventRequest request, EventResponse response)
    {
        response.Title.Should().Be(request.Title);
        response.Description.Should().Be(request.Description);
        response.StartAt.Should().Be(request.StartAt!.Value.ToUniversalTime());
        response.EndAt.Should().Be(request.EndAt!.Value.ToUniversalTime());
        response.StartAt.Kind.Should().Be(DateTimeKind.Utc);
        response.EndAt.Kind.Should().Be(DateTimeKind.Utc);
    }

    private static void AssertPage(PaginatedResult result, Guid[] expectedIds, int totalCount, int page)
    {
        result.TotalCount.Should().Be(totalCount);
        result.Page.Should().Be(page);
        result.Count.Should().Be(expectedIds.Length);
        result.Count.Should().Be(result.Items.Length);
        result.Items.Select(item => item.Id).Should().Equal(expectedIds);
    }
}
