namespace EventApi.Events.Contracts;

public sealed class PaginatedResult
{
    public int TotalCount { get; init; }
    public EventResponse[] Items { get; init; } = [];
    public int Page { get; init; }
    public int Count => Items.Length;
}
