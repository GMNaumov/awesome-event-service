using EventApi.Events.Contracts;

namespace EventApi.Events;

public interface IEventService
{
    Task<PaginatedResult> GetAllAsync(
        string? title = null, DateTime? from = null, DateTime? to = null,
        int page = 1, int pageSize = 10,
        CancellationToken cancellationToken = default);
    Task<EventResponse?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<EventWriteResult> CreateAsync(EventRequest request, CancellationToken cancellationToken = default);
    Task<EventWriteResult> UpdateAsync(Guid id, EventRequest request, CancellationToken cancellationToken = default);
    Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default);
}
