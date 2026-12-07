using JobTracker.Domain.Common;

namespace JobTracker.Domain.Notes;

/// <summary>
/// Шаг плана обучения: курс, книга, тема — проходятся по очереди. Очередь задаёт <see cref="Order"/>
/// (дробное число: шаг можно поставить между соседями, не трогая остальные). Текущий шаг — первый непройденный.
/// </summary>
public sealed class PlanStep : Entity, IUserOwned
{
    public const int TitleMaxLength = 300;
    public const int NoteMaxLength = 5000;

    public string Title { get; private set; } = null!;
    public string Note { get; private set; } = "";
    public double Order { get; private set; }
    public DateOnly CreatedOn { get; private set; }

    /// <summary>Когда шаг пройден; null — ещё в очереди.</summary>
    public DateOnly? DoneOn { get; private set; }

    private PlanStep() { } // для EF Core

    public static PlanStep Create(string title, double order, DateOnly createdOn, Guid? id = null)
    {
        var step = new PlanStep { CreatedOn = createdOn, Id = id ?? Guid.CreateVersion7() };
        step.Update(title, "", order, null);
        return step;
    }

    /// <summary>Всё состояние шага целиком — так повтор запроса из офлайн-очереди даёт тот же результат.</summary>
    public void Update(string title, string? note, double order, DateOnly? doneOn)
    {
        if (string.IsNullOrWhiteSpace(title))
            throw new DomainException("У шага плана нет названия.");
        if (title.Trim().Length > TitleMaxLength)
            throw new DomainException($"Название шага длиннее {TitleMaxLength} символов — подробности лучше в «Подробнее».");
        if (note?.Length > NoteMaxLength)
            throw new DomainException($"«Подробнее» длиннее {NoteMaxLength} символов.");
        if (!double.IsFinite(order))
            throw new DomainException("Неверное место шага в плане.");

        Title = title.Trim();
        Note = note?.TrimEnd() ?? "";
        Order = order;
        DoneOn = doneOn;
    }
}
