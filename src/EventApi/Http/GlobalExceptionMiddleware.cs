using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace EventApi.Http;

internal sealed class GlobalExceptionMiddleware(
    RequestDelegate next, ILogger<GlobalExceptionMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context, IProblemDetailsService problemDetailsService)
    {
        try
        {
            await next(context);

            if (context.Response.StatusCode >= StatusCodes.Status400BadRequest)
            {
                LogFailure(context, context.Response.StatusCode);
            }
        }
        catch (Exception exception) when (
            exception is OperationCanceledException or IOException && context.RequestAborted.IsCancellationRequested)
        {
            logger.LogDebug(exception, "Клиент прервал запрос {Path}.", context.Request.Path);
            if (!context.Response.HasStarted)
            {
                context.Response.StatusCode = StatusCodes.Status499ClientClosedRequest;
            }
        }
        catch (Exception exception)
        {
            var statusCode = exception is BadHttpRequestException badRequest
                ? badRequest.StatusCode
                : StatusCodes.Status500InternalServerError;

            LogFailure(context, statusCode, exception);

            // После отправки заголовков заменить ответ на Problem Details уже нельзя.
            if (context.Response.HasStarted)
            {
                throw;
            }

            context.Response.Clear();
            context.Response.StatusCode = statusCode;

            await problemDetailsService.WriteAsync(new ProblemDetailsContext
            {
                HttpContext = context,
                Exception = exception,
                ProblemDetails = new ProblemDetails { Status = context.Response.StatusCode }
            });
        }
    }

    private void LogFailure(HttpContext context, int statusCode, Exception? exception = null)
    {
        var level = statusCode >= StatusCodes.Status500InternalServerError
            ? LogLevel.Error
            : LogLevel.Warning;

        logger.Log(level, exception,
            "Запрос {Method} {Path} завершился с ошибкой HTTP {StatusCode}. TraceId: {TraceId}",
            context.Request.Method, context.Request.Path, statusCode,
            Activity.Current?.Id ?? context.TraceIdentifier);
    }
}
