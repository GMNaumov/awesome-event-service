using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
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

    [Theory]
    [InlineData("2026-12-01T21:00:00+03:00", "2026-12-01T22:00:00+03:00", false)]
    [InlineData("2026-12-01T13:00:00-05:00", "2026-12-01T14:00:00-05:00", true)]
    public async Task WriteAndFilter_WithNonZeroOffset_UsesUtc(string startAt, string endAt, bool update)
    {
        var original = await CreateEventAsync();
        var path = update ? $"/events/{original.Id}" : "/events";
        using var request = new HttpRequestMessage(update ? HttpMethod.Put : HttpMethod.Post, path)
        {
            Content = JsonContent.Create(new { title = "Offset event", startAt, endAt })
        };

        using var response = await client.SendAsync(request);

        response.StatusCode.Should().Be(update ? HttpStatusCode.OK : HttpStatusCode.Created);
        var saved = (await response.Content.ReadFromJsonAsync<EventResponse>())!;
        saved.StartAt.Should().Be(new DateTime(2026, 12, 1, 18, 0, 0, DateTimeKind.Utc));
        saved.EndAt.Should().Be(new DateTime(2026, 12, 1, 19, 0, 0, DateTimeKind.Utc));
        saved.StartAt.Kind.Should().Be(DateTimeKind.Utc);
        saved.EndAt.Kind.Should().Be(DateTimeKind.Utc);
        if (update)
        {
            saved.Id.Should().Be(original.Id);
        }
        var query = $"/events?title=Offset&from={Uri.EscapeDataString(startAt)}&to={Uri.EscapeDataString(endAt)}";
        var page = (await client.GetFromJsonAsync<PaginatedResult>(query))!;
        page.TotalCount.Should().Be(1);
        page.Count.Should().Be(1);
        page.Items.Should().ContainSingle().Which.Should().BeEquivalentTo(saved);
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
    public async Task DeleteEvent_FollowingReadUpdateAndDelete_ReturnNotFound()
    {
        var created = await CreateEventAsync();
        var path = $"/events/{created.Id}";
        using var deleted = await client.DeleteAsync(path);
        deleted.StatusCode.Should().Be(HttpStatusCode.NoContent);

        using var read = await client.GetAsync(path);
        await AssertProblemAsync(read, 404, path);
        using var updated = await client.PutAsJsonAsync(path, ValidRequest());
        await AssertProblemAsync(updated, 404, path);
        using var repeatedDelete = await client.DeleteAsync(path);
        await AssertProblemAsync(repeatedDelete, 404, path);
    }

    private async Task<EventResponse> CreateEventAsync()
    {
        using var response = await client.PostAsJsonAsync("/events", ValidRequest());
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = (await response.Content.ReadFromJsonAsync<EventResponse>())!;
        response.Headers.Location.Should().NotBeNull();
        response.Headers.Location!.ToString().Should().EndWith($"/events/{created.Id}");
        return created;
    }

    private static EventRequest ValidRequest() => new()
    {
        Title = "C# meetup",
        StartAt = new DateTime(2026, 12, 1, 18, 0, 0, DateTimeKind.Utc),
        EndAt = new DateTime(2026, 12, 1, 19, 0, 0, DateTimeKind.Utc)
    };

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
