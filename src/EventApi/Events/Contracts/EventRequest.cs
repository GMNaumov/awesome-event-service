using System.ComponentModel.DataAnnotations;

namespace EventApi.Events.Contracts;

public class EventRequest
{
    [Required(ErrorMessage = "Название события не должно быть пустым или состоять только из пробелов.")]
    public string? Title { get; init; }

    public string? Description { get; init; }

    [Required(ErrorMessage = "Укажите дату начала.")]
    public DateTime? StartAt { get; init; }

    [Required(ErrorMessage = "Укажите дату окончания.")]
    public DateTime? EndAt { get; init; }
}
