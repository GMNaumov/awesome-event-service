using System.ComponentModel.DataAnnotations;

namespace EventApi.Events.Contracts;

public class EventRequest : IValidatableObject
{
    [Required(ErrorMessage = "Название события не должно быть пустым или состоять только из пробелов.")]
    public string? Title { get; init; }

    public string? Description { get; init; }

    [Required(ErrorMessage = "Укажите дату начала.")]
    public DateTime? StartAt { get; init; }

    [Required(ErrorMessage = "Укажите дату окончания.")]
    public DateTime? EndAt { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (StartAt is { Kind: DateTimeKind.Unspecified })
        {
            yield return new ValidationResult(
                "Дата начала должна содержать информацию о часовом поясе.", [nameof(StartAt)]);
        }

        if (EndAt is { Kind: DateTimeKind.Unspecified })
        {
            yield return new ValidationResult(
                "Дата окончания должна содержать информацию о часовом поясе.", [nameof(EndAt)]);
        }

        if (StartAt is { Kind: not DateTimeKind.Unspecified } startAt &&
            EndAt is { Kind: not DateTimeKind.Unspecified } endAt &&
            endAt.ToUniversalTime() <= startAt.ToUniversalTime())
        {
            yield return new ValidationResult(
                "Дата окончания должна быть позже даты начала.", [nameof(EndAt)]);
        }
    }
}
