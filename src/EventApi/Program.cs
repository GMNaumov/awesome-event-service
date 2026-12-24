using System.ComponentModel.DataAnnotations;
using System.Text;
using EventApi.Bookings;
using EventApi.Events;
using EventApi.Events.Contracts;
using EventApi.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.Net.Http.Headers;
using Microsoft.OpenApi;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi(options => options.AddSchemaTransformer((schema, context, _) =>
{
    if (context.JsonPropertyInfo?.AttributeProvider?.IsDefined(typeof(RequiredAttribute), inherit: true) == true)
    {
        schema.Type &= ~JsonSchemaType.Null;
    }

    return Task.CompletedTask;
}));
// Регистрируем первым, чтобы возвращать JSON Problem Details независимо от Accept.
builder.Services.AddSingleton<IProblemDetailsWriter, FallbackProblemDetailsWriter>();
builder.Services.AddProblemDetails(options =>
{
    options.CustomizeProblemDetails = context =>
    {
        var problem = context.ProblemDetails;
        var request = context.HttpContext.Request;
        problem.Instance ??= request.PathBase.Add(request.Path).ToUriComponent();
        problem.Title = problem.Status switch
        {
            StatusCodes.Status400BadRequest when problem is HttpValidationProblemDetails =>
                "Ошибка валидации",
            StatusCodes.Status400BadRequest => "Некорректный запрос",
            StatusCodes.Status404NotFound => "Ресурс не найден",
            StatusCodes.Status405MethodNotAllowed => "Метод не поддерживается",
            StatusCodes.Status415UnsupportedMediaType => "Неподдерживаемый тип содержимого",
            StatusCodes.Status500InternalServerError => "Внутренняя ошибка сервера",
            _ => "Ошибка при обработке запроса"
        };
        problem.Detail ??= problem.Status switch
        {
            StatusCodes.Status400BadRequest when problem is HttpValidationProblemDetails =>
                "Исправьте ошибки валидации.",
            StatusCodes.Status400BadRequest when HttpMethods.IsGet(request.Method) =>
                "Проверьте параметры строки запроса: page и pageSize должны быть целыми числами, from и to — датами в формате ISO 8601 с часовым поясом.",
            StatusCodes.Status400BadRequest =>
                "Ожидается JSON-объект с значениями ожидаемых типов.",
            StatusCodes.Status404NotFound =>
                "Маршрут с указанным адресом не найден.",
            StatusCodes.Status405MethodNotAllowed =>
                "Используйте один из доступных методов HTTP.",
            StatusCodes.Status415UnsupportedMediaType =>
                "Отправьте тело запроса в формате JSON с заголовком Content-Type: application/json и кодировкой UTF-8.",
            StatusCodes.Status500InternalServerError =>
                "При обработке запроса произошла внутренняя ошибка сервера. Повторите попытку позже.",
            _ => null
        };
    };
});
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);
builder.Services.AddSingleton<IEventService, InMemoryEventService>();
builder.Services.AddSingleton<BookingService>();
builder.Services.AddSingleton<IBookingService>(services => services.GetRequiredService<BookingService>());
builder.Services.AddHostedService<BookingBackgroundService>();

var app = builder.Build();

app.UseMiddleware<GlobalExceptionMiddleware>();
app.UseStatusCodePages();

app.Use(async (context, next) =>
{
    var request = context.Request;
    if (context.GetEndpoint()?.Metadata.GetMetadata<IAcceptsMetadata>()?.RequestType == typeof(EventRequest) &&
        context.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody == true &&
        MediaTypeHeaderValue.TryParse(request.ContentType, out var contentType) &&
        contentType.Charset.HasValue)
    {
        var charset = HeaderUtilities.RemoveQuotes(contentType.Charset);
        try
        {
            if (Encoding.GetEncoding(charset.Value!).CodePage != Encoding.UTF8.CodePage)
            {
                context.Response.StatusCode = StatusCodes.Status415UnsupportedMediaType;
                return;
            }
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException)
        {
            context.Response.StatusCode = StatusCodes.Status415UnsupportedMediaType;
            return;
        }

        if (charset != contentType.Charset)
        {
            contentType.Charset = charset;
            request.ContentType = contentType.ToString();
        }
    }

    await next(context);
});

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();

    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/openapi/v1.json", "Event API v1");
    });
}

app.MapEventEndpoints();
app.MapBookingEndpoints();

app.Run();

// Точка входа доступна интеграционным тестам через WebApplicationFactory.
public partial class Program { }
