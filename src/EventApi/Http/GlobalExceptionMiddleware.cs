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
            logger.LogError(exception, "Необработанное исключение при обработке запроса {Path}. TraceId: {TraceId}",
                context.Request.Path, Activity.Current?.Id ?? context.TraceIdentifier);

            // После отправки заголовков заменить ответ на Problem Details уже нельзя.
            if (context.Response.HasStarted)
            {
                throw;
            }

            context.Response.Clear();
            context.Response.StatusCode = exception is BadHttpRequestException badRequest
                ? badRequest.StatusCode
                : StatusCodes.Status500InternalServerError;

            await problemDetailsService.WriteAsync(new ProblemDetailsContext
            {
                HttpContext = context,
                Exception = exception,
                ProblemDetails = new ProblemDetails { Status = context.Response.StatusCode }
            });
        }
    }
}
