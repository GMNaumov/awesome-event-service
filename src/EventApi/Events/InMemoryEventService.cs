using System.ComponentModel.DataAnnotations;
using EventApi.Events.Contracts;

namespace EventApi.Events;

public class InMemoryEventService : IEventService
{
    private readonly Dictionary<Guid, Event> events = new();
    private readonly Lock sync = new();

    public Task<PaginatedResult> GetAllAsync(
        string? title = null, DateTime? from = null, DateTime? to = null,
        int page = 1, int pageSize = 10,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var fromUtc = from?.ToUniversalTime();
        var toUtc = to?.ToUniversalTime();

        lock (sync)
        {
            IEnumerable<Event> query = events.Values;

            if (title is not null)
            {
                query = query.Where(storedEvent => storedEvent.Title.Contains(title, StringComparison.OrdinalIgnoreCase));
            }

            if (fromUtc is not null)
            {
                query = query.Where(storedEvent => storedEvent.StartAt >= fromUtc.Value);
            }

            if (toUtc is not null)
            {
                query = query.Where(storedEvent => storedEvent.EndAt <= toUtc.Value);
            }

            var totalCount = query.Count();
            // Ограничиваем смещение количеством совпадений, чтобы избежать переполнения int.
            var offset = (int)Math.Min((long)(page - 1) * pageSize, totalCount);

            var items = query
                .OrderBy(storedEvent => storedEvent.StartAt)
                .ThenBy(storedEvent => storedEvent.Id)
                .Skip(offset)
                .Take(pageSize)
                .Select(ToResponse)
                .ToArray();

            return Task.FromResult(new PaginatedResult
            {
                TotalCount = totalCount,
                Items = items,
                Page = page
            });
        }
    }

    public Task<EventResponse?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (sync)
        {
            return Task.FromResult(events.TryGetValue(id, out var storedEvent) ? ToResponse(storedEvent) : null);
        }
    }

    public Task<EventWriteResult> CreateAsync(EventRequest request, CancellationToken cancellationToken = default)
        => SaveAsync(null, request, cancellationToken);

    public Task<EventWriteResult> UpdateAsync(
        Guid id, EventRequest request, CancellationToken cancellationToken = default)
        => SaveAsync(id, request, cancellationToken);

    public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (sync)
        {
            return Task.FromResult(events.Remove(id));
        }
    }

    private Task<EventWriteResult> SaveAsync(Guid? id, EventRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);

        var errors = Validate(request);
        if (errors.Count > 0)
        {
            return Task.FromResult<EventWriteResult>(new EventWriteResult.Invalid(errors));
        }

        var storedEvent = new Event
        {
            Id = id ?? Guid.NewGuid(),
            Title = request.Title!,
            Description = request.Description,
            StartAt = request.StartAt!.Value.ToUniversalTime(),
            EndAt = request.EndAt!.Value.ToUniversalTime()
        };

        lock (sync)
        {
            if (id is null)
            {
                events.Add(storedEvent.Id, storedEvent);
            }
            else if (events.ContainsKey(storedEvent.Id))
            {
                events[storedEvent.Id] = storedEvent;
            }
            else
            {
                return Task.FromResult<EventWriteResult>(new EventWriteResult.NotFound());
            }
        }

        return Task.FromResult<EventWriteResult>(new EventWriteResult.Saved(ToResponse(storedEvent)));
    }

    private static Dictionary<string, string[]> Validate(EventRequest request)
    {
        var validationResults = new List<ValidationResult>();
        // TryValidateObject пропускает IValidatableObject при ошибках атрибутов свойств.
        // Проверяем оба набора правил, чтобы вернуть все ошибки одним ответом.
        foreach (var property in typeof(EventRequest).GetProperties())
        {
            var context = new ValidationContext(request) { MemberName = property.Name };
            Validator.TryValidateProperty(property.GetValue(request), context, validationResults);
        }

        validationResults.AddRange(request.Validate(new ValidationContext(request)));

        return validationResults
            .SelectMany(result => result.MemberNames.Select(name => (Name: name, result.ErrorMessage)))
            .GroupBy(error => error.Name)
            .ToDictionary(group => group.Key, group => group.Select(error => error.ErrorMessage!).ToArray());
    }

    private static EventResponse ToResponse(Event source) => new()
    {
        Id = source.Id,
        Title = source.Title,
        Description = source.Description,
        StartAt = source.StartAt,
        EndAt = source.EndAt
    };
}
