using EventApi.Http;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Logging;

namespace AwesomeEventService.Tests;

public sealed class GlobalExceptionMiddlewareTests : IDisposable
{
    private readonly TestLogProvider logs = new();
    private readonly ILoggerFactory loggerFactory;

    public GlobalExceptionMiddlewareTests()
    {
        loggerFactory = LoggerFactory.Create(logging => logging.SetMinimumLevel(LogLevel.Debug).AddProvider(logs));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task InvokeAsync_ClientAborted_Uses499OnlyBeforeResponseStarts(
        bool ioFailure, bool responseStarted)
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        using var body = new MemoryStream();
        var originalBody = responseStarted ? "Partial response"u8.ToArray() : [];
        body.Write(originalBody);
        var context = CreateContext(body, responseStarted);
        context.RequestAborted = cancellation.Token;
        Exception exception = ioFailure
            ? new IOException("Client disconnected")
            : new OperationCanceledException(cancellation.Token);
        var middleware = CreateMiddleware(exception);
        var problemDetails = new RecordingProblemDetailsService();

        await middleware.InvokeAsync(context, problemDetails);

        context.Response.StatusCode.Should().Be(responseStarted
            ? StatusCodes.Status202Accepted
            : StatusCodes.Status499ClientClosedRequest);
        context.Response.Headers["X-Test"].ToString().Should().Be("Preserved");
        body.ToArray().Should().Equal(originalBody);
        problemDetails.WriteCount.Should().Be(0);
        var entry = logs.Entries.Should().ContainSingle().Which;
        entry.Level.Should().Be(LogLevel.Debug);
        entry.Exception.Should().BeSameAs(exception);
        entry.Properties["Path"]!.ToString().Should().Be("/events");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InvokeAsync_DisconnectExceptionWithoutRequestCancellation_Returns500(bool ioFailure)
    {
        using var body = new MemoryStream();
        var context = CreateContext(body, responseStarted: false);
        Exception exception = ioFailure
            ? new IOException("Storage read failed")
            : new OperationCanceledException("Internal operation cancelled");
        var middleware = CreateMiddleware(exception);
        var problemDetails = new RecordingProblemDetailsService();

        await middleware.InvokeAsync(context, problemDetails);

        context.Response.StatusCode.Should().Be(StatusCodes.Status500InternalServerError);
        problemDetails.WriteCount.Should().Be(1);
        problemDetails.WrittenContext.Should().NotBeNull();
        problemDetails.WrittenContext!.HttpContext.Should().BeSameAs(context);
        problemDetails.WrittenContext.Exception.Should().BeSameAs(exception);
        problemDetails.WrittenContext.ProblemDetails.Status.Should().Be(StatusCodes.Status500InternalServerError);
        var entry = logs.Entries.Should().ContainSingle().Which;
        entry.Level.Should().Be(LogLevel.Error);
        entry.Exception.Should().BeSameAs(exception);
    }

    [Theory]
    [InlineData(StatusCodes.Status400BadRequest)]
    [InlineData(StatusCodes.Status500InternalServerError)]
    public async Task InvokeAsync_ResponseAlreadyStarted_RethrowsOriginalExceptionAndPreservesResponse(int statusCode)
    {
        using var body = new MemoryStream();
        var originalBody = "Partial response"u8.ToArray();
        body.Write(originalBody);
        var context = CreateContext(body, responseStarted: true);
        Exception exception = statusCode == StatusCodes.Status400BadRequest
            ? new BadHttpRequestException("Invalid request", statusCode)
            : new InvalidOperationException("Private failure details");
        var middleware = CreateMiddleware(exception);
        var problemDetails = new RecordingProblemDetailsService();

        Func<Task> act = () => middleware.InvokeAsync(context, problemDetails);

        var thrown = await act.Should().ThrowAsync<Exception>();
        thrown.Which.Should().BeSameAs(exception);
        context.Response.StatusCode.Should().Be(StatusCodes.Status202Accepted);
        context.Response.Headers["X-Test"].ToString().Should().Be("Preserved");
        body.ToArray().Should().Equal(originalBody);
        problemDetails.WriteCount.Should().Be(0);
        var entry = logs.Entries.Should().ContainSingle().Which;
        entry.Level.Should().Be(statusCode == StatusCodes.Status400BadRequest ? LogLevel.Warning : LogLevel.Error);
        entry.Exception.Should().BeSameAs(exception);
        entry.Properties["Method"].Should().Be("GET");
        entry.Properties["Path"]!.ToString().Should().Be("/events");
        entry.Properties["StatusCode"].Should().Be(statusCode);
        entry.Properties["TraceId"].Should().Be(context.TraceIdentifier);
    }

    [Fact]
    public async Task InvokeAsync_UnrelatedExceptionWhenClientAborted_Returns500()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        using var body = new MemoryStream();
        var context = CreateContext(body, responseStarted: false);
        context.RequestAborted = cancellation.Token;
        var exception = new InvalidOperationException("Internal failure");
        var middleware = CreateMiddleware(exception);
        var problemDetails = new RecordingProblemDetailsService();

        await middleware.InvokeAsync(context, problemDetails);

        context.Response.StatusCode.Should().Be(StatusCodes.Status500InternalServerError);
        problemDetails.WriteCount.Should().Be(1);
        problemDetails.WrittenContext!.Exception.Should().BeSameAs(exception);
        var entry = logs.Entries.Should().ContainSingle().Which;
        entry.Level.Should().Be(LogLevel.Error);
        entry.Exception.Should().BeSameAs(exception);
    }

    private GlobalExceptionMiddleware CreateMiddleware(Exception exception) => new(
        _ => Task.FromException(exception), loggerFactory.CreateLogger<GlobalExceptionMiddleware>());

    private static DefaultHttpContext CreateContext(Stream body, bool responseStarted)
    {
        var context = new DefaultHttpContext();
        context.Features.Set<IHttpResponseFeature>(new TestResponseFeature(responseStarted));
        context.Request.Method = "GET";
        context.Request.Path = "/events";
        context.Response.Body = body;
        context.Response.StatusCode = StatusCodes.Status202Accepted;
        context.Response.Headers["X-Test"] = "Preserved";
        return context;
    }

    public void Dispose() => loggerFactory.Dispose();

    private sealed class TestResponseFeature(bool responseStarted) : HttpResponseFeature
    {
        public override bool HasStarted => responseStarted;
    }

    private sealed class RecordingProblemDetailsService : IProblemDetailsService
    {
        public int WriteCount { get; private set; }
        public ProblemDetailsContext? WrittenContext { get; private set; }

        public ValueTask WriteAsync(ProblemDetailsContext context)
        {
            WriteCount++;
            WrittenContext = context;
            return ValueTask.CompletedTask;
        }

        public async ValueTask<bool> TryWriteAsync(ProblemDetailsContext context)
        {
            await WriteAsync(context);
            return true;
        }
    }
}
