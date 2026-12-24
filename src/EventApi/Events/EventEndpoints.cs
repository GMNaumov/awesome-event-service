using System.Text.Json;
using EventApi.Bookings;
using EventApi.Events.Contracts;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.OpenApi;

namespace EventApi.Events;

internal static class EventEndpoints
{
    private const string GetEventByIdRoute = "GetEventById";

    public static void MapEventEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var events = endpoints.MapGroup("/events")
            .WithTags("EventApi")
            .ProducesProblem(StatusCodes.Status500InternalServerError);

        events.MapGet("", GetAllAsync)
            .ProducesValidationProblem();

        events.MapGet("/{id:guid}", GetByIdAsync)
            .WithName(GetEventByIdRoute)
            .ProducesProblem(StatusCodes.Status404NotFound);

        events.MapPost("", CreateAsync)
            .ProducesProblem(StatusCodes.Status415UnsupportedMediaType);

        events.MapPost("/{id:guid}/book", BookAsync)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .AddOpenApiOperationTransformer((operation, _, _) =>
            {
                var accepted = (OpenApiResponse)operation.Responses!["202"];
                accepted.Headers ??= new Dictionary<string, IOpenApiHeader>();
                accepted.Headers["Location"] = new OpenApiHeader
                {
                    Description = "Адрес созданной брони.",
                    Schema = new OpenApiSchema { Type = JsonSchemaType.String, Format = "uri" }
                };
                return Task.CompletedTask;
            });

        events.MapPut("/{id:guid}", UpdateAsync)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status415UnsupportedMediaType);

        events.MapDelete("/{id:guid}", DeleteAsync)
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static async Task<Results<Ok<PaginatedResult>, ValidationProblem>> GetAllAsync(
        string? title, DateTime? from, DateTime? to,
        IEventService service, CancellationToken cancellationToken,
        int page = 1, int pageSize = 10)
    {
        var errors = new Dictionary<string, string[]>();
        if (page < 1)
        {
            errors[nameof(page)] = ["Номер страницы должен быть не меньше 1."];
        }

        if (pageSize < 1)
        {
            errors[nameof(pageSize)] = ["Количество элементов на странице должно быть не меньше 1."];
        }

        if (errors.Count > 0)
        {
            return ToValidationProblem(errors);
        }

        return TypedResults.Ok(await service.GetAllAsync(title, from, to, page, pageSize, cancellationToken));
    }

    private static async Task<Results<Ok<EventResponse>, ProblemHttpResult>> GetByIdAsync(
        Guid id, IEventService service, CancellationToken cancellationToken)
    {
        var response = await service.GetByIdAsync(id, cancellationToken);
        return response is null ? EventNotFound() : TypedResults.Ok(response);
    }

    private static async Task<Results<CreatedAtRoute<EventResponse>, ValidationProblem>> CreateAsync(
        EventRequest request, IEventService service, CancellationToken cancellationToken)
    {
        var result = await service.CreateAsync(request, cancellationToken);
        return result switch
        {
            EventWriteResult.Saved(var response) =>
                TypedResults.CreatedAtRoute(response, GetEventByIdRoute, new { id = response.Id }),
            EventWriteResult.Invalid(var errors) => ToValidationProblem(errors),
            _ => throw new InvalidOperationException("В процессе создания события произошла ошибка.")
        };
    }

    private static async Task<Results<AcceptedAtRoute<Booking>, ProblemHttpResult>> BookAsync(
        Guid id, IEventService events, IBookingService bookings, CancellationToken cancellationToken)
    {
        if (await events.GetByIdAsync(id, cancellationToken) is null)
        {
            return EventNotFound();
        }

        cancellationToken.ThrowIfCancellationRequested();
        var booking = await bookings.CreateBookingAsync(id);
        return TypedResults.AcceptedAtRoute(booking, BookingEndpoints.GetBookingByIdRoute, new { id = booking.Id });
    }

    private static async Task<Results<Ok<EventResponse>, ProblemHttpResult, ValidationProblem>> UpdateAsync(
        Guid id, EventRequest request, IEventService service, CancellationToken cancellationToken)
    {
        var result = await service.UpdateAsync(id, request, cancellationToken);
        return result switch
        {
            EventWriteResult.Saved(var response) => TypedResults.Ok(response),
            EventWriteResult.Invalid(var errors) => ToValidationProblem(errors),
            EventWriteResult.NotFound => EventNotFound(),
            _ => throw new InvalidOperationException("В процессе обновления события произошла ошибка.")
        };
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> DeleteAsync(
        Guid id, IEventService service, CancellationToken cancellationToken)
    {
        var deleted = await service.DeleteAsync(id, cancellationToken);
        return deleted ? TypedResults.NoContent() : EventNotFound();
    }

    private static ProblemHttpResult EventNotFound()
    {
        return TypedResults.Problem(
            statusCode: StatusCodes.Status404NotFound,
            detail: "Событие с указанным идентификатором не найдено.");
    }

    private static ValidationProblem ToValidationProblem(Dictionary<string, string[]> errors)
    {
        return TypedResults.ValidationProblem(errors.ToDictionary(
            error => JsonNamingPolicy.CamelCase.ConvertName(error.Key),
            error => error.Value));
    }
}
