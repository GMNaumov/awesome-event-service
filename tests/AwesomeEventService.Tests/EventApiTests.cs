using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using EventApi.Bookings;
using EventApi.Events;
using EventApi.Events.Contracts;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace AwesomeEventService.Tests;

public sealed class EventApiTests : IDisposable
{
    private readonly EventApiFactory factory = new();
    private readonly HttpClient client;

    public EventApiTests() => client = factory.CreateClient();

    [Fact]
    public async Task GetEvent_ExistingId_ReturnsRequestedEvent()
    {
        var request = new EventRequest
        {
            Title = "Requested meetup",
            Description = "Details of the requested event",
            StartAt = ValidRequest().StartAt,
            EndAt = ValidRequest().EndAt
        };
        var created = await CreateEventAsync(request);
        await CreateEventAsync(ValidRequest("Other event", dayOffset: 1));

        using var response = await client.GetAsync($"/events/{created.Id}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/json");
        var stored = await response.Content.ReadFromJsonAsync<EventResponse>();
        stored.Should().BeEquivalentTo(created);
        factory.Logs.Entries.Should().BeEmpty();
    }

    [Theory]
    [InlineData("title=MEET&from=2026-12-01T18:00:00Z", "Later meetup")]
    [InlineData("title=MEET&to=2026-12-01T19:00:00Z", "C# meetup")]
    public async Task GetEvents_TitleAndOneDateBound_FiltersBeforePagination(string query, string expectedTitle)
    {
        var earlier = await CreateEventAsync(ValidRequest("Earlier meetup", dayOffset: -1));
        var boundary = await CreateEventAsync();
        await CreateEventAsync(ValidRequest("Workshop"));
        var later = await CreateEventAsync(ValidRequest("Later meetup", dayOffset: 1));
        var expected = new[] { earlier, boundary, later }.Single(item => item.Title == expectedTitle);

        using var response = await client.GetAsync($"/events?{query}&page=2&pageSize=1");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var page = (await response.Content.ReadFromJsonAsync<PaginatedResult>())!;
        page.TotalCount.Should().Be(2);
        page.Page.Should().Be(2);
        page.Count.Should().Be(1);
        page.Items.Should().ContainSingle().Which.Should().BeEquivalentTo(expected);
    }

    [Theory]
    [InlineData("{}", new[] { "title", "startAt", "endAt" })]
    [InlineData("""{"title":" ","startAt":"2026-12-02T18:00:00Z","endAt":"2026-12-02T19:00:00Z"}""",
        new[] { "title" })]
    [InlineData("""{"title":"Rejected update","startAt":"2026-12-02T18:00:00Z","endAt":"2026-12-02T18:00:00Z"}""",
        new[] { "endAt" })]
    public async Task UpdateEvent_InvalidRequest_ReturnsFieldErrorsAndPreservesEvent(
        string body, string[] expectedFields)
    {
        var created = await CreateEventAsync();
        var path = $"/events/{created.Id}";
        using var content = new StringContent(body, Encoding.UTF8, "application/json");

        using var response = await client.PutAsync(path, content);
        var stored = await client.GetFromJsonAsync<EventResponse>(path);

        var problem = await AssertProblemAsync(response, 400, path);
        problem.GetProperty("title").GetString().Should().Be("Ошибка валидации");
        var errors = problem.GetProperty("errors");
        errors.EnumerateObject().Select(field => field.Name).Should().BeEquivalentTo(expectedFields);
        foreach (var field in expectedFields)
        {
            errors.GetProperty(field).EnumerateArray().Select(error => error.GetString()).Should()
                .NotBeEmpty().And.OnlyContain(error => !string.IsNullOrWhiteSpace(error));
        }
        stored.Should().BeEquivalentTo(created);
        var entry = factory.Logs.Entries.Should().ContainSingle().Which;
        AssertLog(entry, LogLevel.Warning, "PUT", path, 400, problem);
    }

    [Theory]
    [InlineData("POST", "/events", "{}", "application/json", 400)]
    [InlineData("POST", "/events", "", "application/json", 400)]
    [InlineData("POST", "/events", "null", "application/json", 400)]
    [InlineData("POST", "/events", "{\"title\":", "application/json", 400)]
    [InlineData("POST", "/events", "{}", "text/plain", 415)]
    [InlineData("POST", "/events", "{}", "application/json; charset=unknown", 415)]
    [InlineData("POST", "/events", "{}", "application/json; charset=us-ascii", 415)]
    [InlineData("POST", "/events", "{}", "application/json; charset=\"utf-16\"", 415)]
    [InlineData("GET", "/no-such-route", null, null, 404)]
    [InlineData("GET", "/events/not-a-guid", null, null, 404)]
    [InlineData("GET", "/events/00000000-0000-0000-0000-000000000000", null, null, 404)]
    [InlineData("PATCH", "/events", null, null, 405)]
    [InlineData("GET", "/events?page=0&pageSize=-1", null, null, 400)]
    [InlineData("GET", "/events?page=not-an-int", null, null, 400)]
    [InlineData("GET", "/events?pageSize=2147483648", null, null, 400)]
    [InlineData("GET", "/events?from=not-a-date", null, null, 400)]
    [InlineData("GET", "/events?to=not-a-date", null, null, 400)]
    [InlineData("GET", "/events?from=", null, null, 400)]
    [InlineData("GET", "/events?to=", null, null, 400)]
    [InlineData("GET", "/events?from=2027-02-29T00:00:00Z", null, null, 400)]
    public async Task InvalidRequest_ReturnsProblemDetailsAndLogsWarning(
        string method, string path, string? body, string? contentType, int expectedStatus)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        request.Headers.Accept.ParseAdd("text/html");
        if (body is not null)
        {
            request.Content = new ByteArrayContent(Encoding.UTF8.GetBytes(body));
            request.Content.Headers.TryAddWithoutValidation("Content-Type", contentType);
        }

        using var response = await client.SendAsync(request);

        var problem = await AssertProblemAsync(response, expectedStatus, path.Split('?')[0]);
        var entry = factory.Logs.Entries.Should().ContainSingle().Which;
        AssertLog(entry, LogLevel.Warning, method, path.Split('?')[0], expectedStatus, problem);
        if (expectedStatus == 405)
        {
            response.Content.Headers.Allow.Should().Contain(["GET", "POST"]);
        }
    }

    [Theory]
    [InlineData("application/json")]
    [InlineData("application/json; charset=\"utf-8\"")]
    public async Task MissingRequiredFields_ReturnsErrorsWithJsonFieldNames(string contentType)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/events")
        {
            Content = new ByteArrayContent("{}"u8.ToArray())
        };
        request.Content.Headers.TryAddWithoutValidation("Content-Type", contentType);

        using var response = await client.SendAsync(request);

        var problem = await AssertProblemAsync(response, 400, "/events");
        problem.GetProperty("title").GetString().Should().Be("Ошибка валидации");
        var errors = problem.GetProperty("errors");
        errors.EnumerateObject().Select(field => field.Name).Should()
            .BeEquivalentTo("title", "startAt", "endAt");
        errors.GetProperty("title")[0].GetString().Should()
            .Be("Название события не должно быть пустым или состоять только из пробелов.");
        errors.GetProperty("startAt")[0].GetString().Should().Be("Укажите дату начала.");
        errors.GetProperty("endAt")[0].GetString().Should().Be("Укажите дату окончания.");
    }

    [Fact]
    public async Task InvalidPagination_ReturnsErrorsForBothParameters()
    {
        using var response = await client.GetAsync("/events?page=0&pageSize=-1");

        var problem = await AssertProblemAsync(response, 400, "/events");
        problem.GetProperty("errors").EnumerateObject().Select(field => field.Name).Should()
            .BeEquivalentTo("page", "pageSize");
    }

    [Fact]
    public async Task UnhandledException_ReturnsSafeProblemDetailsAndLogsOriginalException()
    {
        var exception = new InvalidOperationException("Private failure details");
        using var failingFactory = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.Replace(ServiceDescriptor.Singleton<IEventService>(new FailingEventService(exception)))));
        using var failingClient = failingFactory.CreateClient();

        using var response = await failingClient.GetAsync("/events");

        var problem = await AssertProblemAsync(response, 500, "/events");
        problem.GetProperty("title").GetString().Should().Be("Внутренняя ошибка сервера");
        problem.GetRawText().Should().NotContain(exception.Message).And.NotContain(nameof(InvalidOperationException));
        var entry = factory.Logs.Entries.Should().ContainSingle().Which;
        AssertLog(entry, LogLevel.Error, "GET", "/events", 500, problem);
        entry.Exception.Should().BeSameAs(exception);
        entry.Exception!.StackTrace.Should().NotBeNullOrWhiteSpace();
    }

    public static TheoryData<string, string> NonZeroOffsetDates => new()
    {
        { "2026-12-01T21:00:00+03:00", "2026-12-01T22:00:00+03:00" },
        { "2026-12-01T13:00:00-05:00", "2026-12-01T14:00:00-05:00" }
    };

    [Theory]
    [MemberData(nameof(NonZeroOffsetDates))]
    public async Task CreateEvent_WithNonZeroOffset_ReturnsUtcDates(string startAt, string endAt)
    {
        var request = new { title = "Offset event", startAt, endAt };

        using var response = await client.PostAsJsonAsync("/events", request);

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var saved = (await response.Content.ReadFromJsonAsync<EventResponse>())!;
        saved.Id.Should().NotBeEmpty();
        AssertUtcDates(saved);
    }

    [Theory]
    [MemberData(nameof(NonZeroOffsetDates))]
    public async Task UpdateEvent_WithNonZeroOffset_ReturnsUtcDatesAndPreservesId(string startAt, string endAt)
    {
        var original = await CreateEventAsync();
        var request = new { title = "Offset event", startAt, endAt };

        using var response = await client.PutAsJsonAsync($"/events/{original.Id}", request);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var saved = (await response.Content.ReadFromJsonAsync<EventResponse>())!;
        saved.Id.Should().Be(original.Id);
        AssertUtcDates(saved);
    }

    [Theory]
    [MemberData(nameof(NonZeroOffsetDates))]
    public async Task GetEvents_WithNonZeroOffsetBounds_ReturnsMatchingEvent(string startAt, string endAt)
    {
        var created = await CreateEventAsync(ValidRequest("Offset event"));
        await CreateEventAsync(ValidRequest("Offset event", dayOffset: -1));
        await CreateEventAsync(ValidRequest("Offset event", dayOffset: 1));
        var query = $"/events?title=Offset&from={Uri.EscapeDataString(startAt)}&to={Uri.EscapeDataString(endAt)}";

        var page = (await client.GetFromJsonAsync<PaginatedResult>(query))!;

        page.TotalCount.Should().Be(1);
        page.Page.Should().Be(1);
        page.Count.Should().Be(1);
        page.Items.Should().ContainSingle().Which.Should().BeEquivalentTo(created);
    }

    [Theory]
    [InlineData("", 1)]
    [InlineData("?title=", 1)]
    [InlineData("?title=%20", 1)]
    [InlineData("?title=%20%20", 0)]
    [InlineData("?title=%09", 0)]
    [InlineData("?from=2026-12-02T00:00:00Z&to=2026-12-01T00:00:00Z", 0)]
    [InlineData("?from=0001-01-01T00:00:00Z&to=9999-12-31T23:59:59.9999999Z", 1)]
    public async Task BoundaryFilters_ReturnExpectedPage(string query, int expectedCount)
    {
        var created = await CreateEventAsync();

        var page = (await client.GetFromJsonAsync<PaginatedResult>("/events" + query))!;

        page.TotalCount.Should().Be(expectedCount);
        page.Count.Should().Be(expectedCount);
        page.Page.Should().Be(1);
        page.Items.Select(item => item.Id).Should().Equal(expectedCount == 1 ? [created.Id] : []);
    }

    [Fact]
    public async Task LargePagination_ReturnsEmptyPageWithoutOverflow()
    {
        await CreateEventAsync();

        var page = (await client.GetFromJsonAsync<PaginatedResult>(
            "/events?page=2147483647&pageSize=2147483647"))!;

        page.TotalCount.Should().Be(1);
        page.Page.Should().Be(int.MaxValue);
        page.Count.Should().Be(0);
        page.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task DeleteEvent_ExistingId_ReturnsNoContent()
    {
        var created = await CreateEventAsync();
        var path = $"/events/{created.Id}";

        using var response = await client.DeleteAsync(path);

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await response.Content.ReadAsByteArrayAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task GetEvent_DeletedId_ReturnsNotFound()
    {
        var path = await CreateDeletedEventPathAsync();

        using var response = await client.GetAsync(path);

        await AssertProblemAsync(response, 404, path);
    }

    [Fact]
    public async Task UpdateEvent_DeletedId_ReturnsNotFound()
    {
        var path = await CreateDeletedEventPathAsync();
        var request = ValidRequest();

        using var response = await client.PutAsJsonAsync(path, request);

        await AssertProblemAsync(response, 404, path);
    }

    [Fact]
    public async Task DeleteEvent_DeletedId_ReturnsNotFound()
    {
        var path = await CreateDeletedEventPathAsync();

        using var response = await client.DeleteAsync(path);

        await AssertProblemAsync(response, 404, path);
    }

    [Fact]
    public async Task BookEvent_ExistingId_ReturnsAcceptedWithBookingLocation()
    {
        var created = await CreateEventAsync();

        using var response = await client.PostAsync($"/events/{created.Id}/book", content: null);

        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/json");
        var booking = (await response.Content.ReadFromJsonAsync<Booking>())!;
        booking.Id.Should().NotBeEmpty();
        booking.EventId.Should().Be(created.Id);
        booking.Status.Should().Be(BookingStatus.Pending);

        var location = response.Headers.Location;
        location.Should().NotBeNull();
        location!.ToString().Should().EndWith($"/bookings/{booking.Id}");
        using var getResponse = await client.GetAsync(location);
        getResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        getResponse.Content.Headers.ContentType!.MediaType.Should().Be("application/json");
        var stored = await getResponse.Content.ReadFromJsonAsync<Booking>();
        stored.Should().BeEquivalentTo(booking);
    }

    [Fact]
    public async Task GetBooking_AfterBackgroundProcessing_ReturnsConfirmedBooking()
    {
        var created = await CreateEventAsync();
        using var response = await client.PostAsync($"/events/{created.Id}/book", content: null);
        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var booking = (await response.Content.ReadFromJsonAsync<Booking>())!;
        booking.ProcessedAt.Should().BeNull();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        Booking? stored;
        do
        {
            await Task.Delay(TimeSpan.FromMilliseconds(100), timeout.Token);
            stored = await client.GetFromJsonAsync<Booking>(response.Headers.Location, timeout.Token);
        } while (stored?.Status == BookingStatus.Pending);

        stored.Should().NotBeNull();
        stored!.Status.Should().Be(BookingStatus.Confirmed);
        stored.ProcessedAt.Should().BeAfter(booking.CreatedAt);
        stored.Id.Should().Be(booking.Id);
        stored.EventId.Should().Be(booking.EventId);
        stored.CreatedAt.Should().Be(booking.CreatedAt);
    }

    [Fact]
    public async Task GetBooking_UnknownId_ReturnsNotFound()
    {
        var path = $"/bookings/{Guid.NewGuid()}";

        using var response = await client.GetAsync(path);

        var problem = await AssertProblemAsync(response, 404, path);
        problem.GetProperty("detail").GetString().Should().Be("Бронь с указанным идентификатором не найдена.");
    }

    [Fact]
    public async Task BookEvent_UnknownId_ReturnsNotFoundWithoutCreatingBooking()
    {
        var path = $"/events/{Guid.NewGuid()}/book";

        using var response = await client.PostAsync(path, content: null);

        await AssertProblemAsync(response, 404, path);
        var bookings = factory.Services.GetRequiredService<IBookingService>();
        (await bookings.GetAllAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task BookEvent_DeletedId_ReturnsNotFoundWithoutCreatingBooking()
    {
        var path = $"{await CreateDeletedEventPathAsync()}/book";

        using var response = await client.PostAsync(path, content: null);

        await AssertProblemAsync(response, 404, path);
        var bookings = factory.Services.GetRequiredService<IBookingService>();
        (await bookings.GetAllAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task OpenApi_BookEvent_DescribesAcceptedAndNotFoundResponses()
    {
        var document = await client.GetFromJsonAsync<JsonElement>("/openapi/v1.json");
        var operation = document.GetProperty("paths").GetProperty("/events/{id}/book").GetProperty("post");
        var id = operation.GetProperty("parameters").EnumerateArray()
            .Single(parameter => parameter.GetProperty("name").GetString() == "id");
        id.GetProperty("in").GetString().Should().Be("path");
        id.GetProperty("required").GetBoolean().Should().BeTrue();
        operation.TryGetProperty("requestBody", out _).Should().BeFalse();

        var responses = operation.GetProperty("responses");
        var accepted = responses.GetProperty("202");
        accepted.GetProperty("headers").GetProperty("Location").GetProperty("schema")
            .GetProperty("format").GetString().Should().Be("uri");
        accepted.GetProperty("content").GetProperty("application/json")
            .TryGetProperty("schema", out _).Should().BeTrue();
        responses.GetProperty("404").GetProperty("content")
            .TryGetProperty("application/problem+json", out _).Should().BeTrue();
    }

    [Fact]
    public async Task OpenApi_GetBooking_DescribesBookingAndNotFoundResponses()
    {
        var document = await client.GetFromJsonAsync<JsonElement>("/openapi/v1.json");
        var operation = document.GetProperty("paths").GetProperty("/bookings/{id}").GetProperty("get");
        var id = operation.GetProperty("parameters").EnumerateArray()
            .Single(parameter => parameter.GetProperty("name").GetString() == "id");
        id.GetProperty("in").GetString().Should().Be("path");
        id.GetProperty("required").GetBoolean().Should().BeTrue();
        id.GetProperty("schema").GetProperty("format").GetString().Should().Be("uuid");

        var responses = operation.GetProperty("responses");
        responses.GetProperty("200").GetProperty("content").GetProperty("application/json").GetProperty("schema")
            .GetProperty("$ref").GetString().Should().Be("#/components/schemas/Booking");
        responses.GetProperty("404").GetProperty("content")
            .TryGetProperty("application/problem+json", out _).Should().BeTrue();
    }

    private async Task<string> CreateDeletedEventPathAsync()
    {
        var created = await CreateEventAsync();
        var path = $"/events/{created.Id}";
        using var response = await client.DeleteAsync(path);
        response.EnsureSuccessStatusCode();
        return path;
    }

    private async Task<EventResponse> CreateEventAsync(EventRequest? request = null)
    {
        using var response = await client.PostAsJsonAsync("/events", request ?? ValidRequest());
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = (await response.Content.ReadFromJsonAsync<EventResponse>())!;
        response.Headers.Location.Should().NotBeNull();
        response.Headers.Location!.ToString().Should().EndWith($"/events/{created.Id}");
        return created;
    }

    private static EventRequest ValidRequest(string title = "C# meetup", int dayOffset = 0) => new()
    {
        Title = title,
        StartAt = new DateTime(2026, 12, 1, 18, 0, 0, DateTimeKind.Utc).AddDays(dayOffset),
        EndAt = new DateTime(2026, 12, 1, 19, 0, 0, DateTimeKind.Utc).AddDays(dayOffset)
    };

    private static void AssertUtcDates(EventResponse response)
    {
        response.StartAt.Should().Be(new DateTime(2026, 12, 1, 18, 0, 0, DateTimeKind.Utc));
        response.EndAt.Should().Be(new DateTime(2026, 12, 1, 19, 0, 0, DateTimeKind.Utc));
        response.StartAt.Kind.Should().Be(DateTimeKind.Utc);
        response.EndAt.Kind.Should().Be(DateTimeKind.Utc);
    }

    private static async Task<JsonElement> AssertProblemAsync(HttpResponseMessage response, int status, string path)
    {
        ((int)response.StatusCode).Should().Be(status);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var problem = document.RootElement;
        problem.GetProperty("status").GetInt32().Should().Be(status);
        problem.GetProperty("instance").GetString().Should().Be(path);
        foreach (var field in new[] { "type", "title", "detail", "traceId" })
        {
            problem.GetProperty(field).GetString().Should().NotBeNullOrWhiteSpace();
        }
        return problem.Clone();
    }

    private static void AssertLog(LogEntry entry, LogLevel level, string method, string path, int status,
        JsonElement problem)
    {
        entry.Level.Should().Be(level);
        entry.Properties["Method"].Should().Be(method);
        entry.Properties["Path"]!.ToString().Should().Be(path);
        entry.Properties["StatusCode"].Should().Be(status);
        entry.Properties["TraceId"].Should().Be(problem.GetProperty("traceId").GetString());
    }

    public void Dispose()
    {
        client.Dispose();
        factory.Dispose();
    }

    private sealed class FailingEventService(Exception exception) : IEventService
    {
        public Task<PaginatedResult> GetAllAsync(string? title = null, DateTime? from = null, DateTime? to = null,
            int page = 1, int pageSize = 10, CancellationToken cancellationToken = default) => throw exception;

        public Task<EventResponse?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<EventWriteResult> CreateAsync(EventRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<EventWriteResult> UpdateAsync(Guid id, EventRequest request,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}
