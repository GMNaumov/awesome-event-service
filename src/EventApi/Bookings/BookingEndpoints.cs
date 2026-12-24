using Microsoft.AspNetCore.Http.HttpResults;

namespace EventApi.Bookings;

internal static class BookingEndpoints
{
    internal const string GetBookingByIdRoute = "GetBookingById";

    public static void MapBookingEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/bookings/{id:guid}", GetByIdAsync)
            .WithName(GetBookingByIdRoute)
            .WithSummary("Получить текущее состояние брони")
            .WithTags("EventApi")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status500InternalServerError);
    }

    private static async Task<Results<Ok<Booking>, ProblemHttpResult>> GetByIdAsync(
        Guid id, IBookingService bookings, CancellationToken cancellationToken)
    {
        var booking = await bookings.GetByIdAsync(id, cancellationToken);
        return booking is null
            ? TypedResults.Problem(
                statusCode: StatusCodes.Status404NotFound,
                detail: "Бронь с указанным идентификатором не найдена.")
            : TypedResults.Ok(booking);
    }
}
