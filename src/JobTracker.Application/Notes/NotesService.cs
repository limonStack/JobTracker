using System.Globalization;
using System.Text;
using JobTracker.Application.Abstractions;
using JobTracker.Domain.Notes;

namespace JobTracker.Application.Notes;

public sealed record IdeaDto(Guid Id, string Title, string Note, string Project, string Question, IdeaStatus Status,
    DateOnly CreatedOn, DateOnly? DoneOn)
{
    public static IdeaDto From(Idea x) => new(x.Id, x.Title, x.Note, x.Project, x.Question, x.Status, x.CreatedOn, x.DoneOn);
}

public sealed record CreateIdeaRequest(string Title);

/// <summary>CreatedOn — только при создании: день, когда идею записали (может быть офлайн, раньше отправки).</summary>
public sealed record UpdateIdeaRequest(string Title, string? Note, string? Project, string? Question, DateOnly? CreatedOn = null);

/// <summary>Day — когда сменили статус; для «применил» это дата применения.</summary>
public sealed record ChangeIdeaStatusRequest(IdeaStatus Status, DateOnly? Day = null);

public sealed record HighlightDto(Guid Id, string Section, string Text, string Prefix, string Suffix, int Start, HighlightColor Color)
{
    public static HighlightDto From(Highlight h) => new(h.Id, h.Section, h.Text, h.Prefix, h.Suffix, h.Start, h.Color);
}

public sealed record SaveHighlightRequest(string Section, string Text, string? Prefix, string? Suffix, int Start, HighlightColor Color);

public sealed record PlanStepDto(Guid Id, string Title, string Note, double Order, DateOnly CreatedOn, DateOnly? DoneOn)
{
    public static PlanStepDto From(PlanStep x) => new(x.Id, x.Title, x.Note, x.Order, x.CreatedOn, x.DoneOn);
}

/// <summary>Шаг целиком (идемпотентно). DoneOn — день, когда шаг пройден, или null; CreatedOn — только при создании.</summary>
public sealed record SavePlanStepRequest(string Title, string? Note, double Order, DateOnly? DoneOn = null, DateOnly? CreatedOn = null);

/// <summary>Заметки, выделения в ответах и план обучения. Null — запись не найдена (или чужая).</summary>
public sealed class NotesService(INotesRepository repository, IUnitOfWork unitOfWork, IUserClock clock)
{
    /// <summary>Заметки (в интерфейсе «идеи» переименованы в «заметки», статусов там нет): свежие сверху.</summary>
    public async Task<IReadOnlyList<IdeaDto>> ListIdeasAsync(CancellationToken ct) =>
        [.. (await repository.ListIdeasAsync(ct))
            .OrderByDescending(x => x.CreatedOn)
            .ThenByDescending(x => x.Id)        // Guid v7 растёт со временем: в один день — тоже свежие сверху
            .Select(IdeaDto.From)];

    public async Task<IdeaDto> CreateIdeaAsync(CreateIdeaRequest request, CancellationToken ct)
    {
        var idea = Idea.Create(request.Title, await clock.TodayAsync(ct));
        repository.Add(idea);
        await unitOfWork.SaveChangesAsync(ct);
        return IdeaDto.From(idea);
    }

    /// <summary>Создать с id от клиента или обновить — идемпотентно, для офлайн-очереди.</summary>
    public async Task<IdeaDto> UpsertIdeaAsync(Guid id, UpdateIdeaRequest request, CancellationToken ct)
    {
        var idea = await repository.GetIdeaAsync(id, ct);
        if (idea is null)
        {
            idea = Idea.Create(request.Title, request.CreatedOn ?? await clock.TodayAsync(ct), id: id);
            repository.Add(idea);
        }

        idea.Update(request.Title, request.Note, request.Project, request.Question);
        await unitOfWork.SaveChangesAsync(ct);
        return IdeaDto.From(idea);
    }

    public Task<IdeaDto?> ChangeIdeaStatusAsync(Guid id, IdeaStatus status, DateOnly? day, CancellationToken ct) =>
        ModifyIdeaAsync(id, (x, today) => x.SetStatus(status, day ?? today), ct);

    public async Task<bool> DeleteIdeaAsync(Guid id, CancellationToken ct)
    {
        if (await repository.GetIdeaAsync(id, ct) is not { } idea)
            return false;
        repository.Remove(idea);
        await unitOfWork.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>Все заметки одним файлом Markdown, свежие сверху — читать глазами и резервная копия.</summary>
    public async Task<string> ExportIdeasMarkdownAsync(CancellationToken ct)
    {
        var sb = new StringBuilder().Append("# Заметки — ").AppendLine(Fmt(await clock.TodayAsync(ct))).AppendLine();
        foreach (var x in await ListIdeasAsync(ct))
        {
            var meta = new[] { x.Project.Length > 0 ? $"проект: {x.Project}" : null, x.Question.Length > 0 ? $"вопрос {x.Question}" : null, Fmt(x.CreatedOn) };
            sb.Append("- **").Append(x.Title).Append("**")
              .AppendLine(string.Concat(meta.Where(m => m is not null).Select(m => " · " + m)));
            foreach (var line in x.Note.Split('\n', StringSplitOptions.None).Where(_ => x.Note.Length > 0))
                sb.Append("  ").AppendLine(line.TrimEnd('\r'));
        }

        return sb.ToString();
    }

    public async Task<IReadOnlyList<HighlightDto>> ListHighlightsAsync(CancellationToken ct) =>
        [.. (await repository.ListHighlightsAsync(ct)).Select(HighlightDto.From)];

    public async Task<HighlightDto> CreateHighlightAsync(SaveHighlightRequest r, CancellationToken ct)
    {
        var highlight = Highlight.Create(r.Section, r.Text, r.Prefix, r.Suffix, r.Start, r.Color);
        repository.Add(highlight);
        await unitOfWork.SaveChangesAsync(ct);
        return HighlightDto.From(highlight);
    }

    /// <summary>
    /// Создать с id от клиента или обновить (смена цвета, слияние с новым выделением; раздел не меняется).
    /// Идемпотентно — для офлайн-очереди.
    /// </summary>
    public async Task<HighlightDto> UpsertHighlightAsync(Guid id, SaveHighlightRequest r, CancellationToken ct)
    {
        if (await repository.GetHighlightAsync(id, ct) is { } highlight)
        {
            highlight.Update(r.Text, r.Prefix, r.Suffix, r.Start, r.Color);
        }
        else
        {
            highlight = Highlight.Create(r.Section, r.Text, r.Prefix, r.Suffix, r.Start, r.Color, id: id);
            repository.Add(highlight);
        }

        await unitOfWork.SaveChangesAsync(ct);
        return HighlightDto.From(highlight);
    }

    public async Task<bool> DeleteHighlightAsync(Guid id, CancellationToken ct)
    {
        if (await repository.GetHighlightAsync(id, ct) is not { } highlight)
            return false;
        repository.Remove(highlight);
        await unitOfWork.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>План обучения по очереди: первый непройденный шаг — текущий.</summary>
    public async Task<IReadOnlyList<PlanStepDto>> ListPlanAsync(CancellationToken ct) =>
        [.. (await repository.ListPlanAsync(ct))
            .OrderBy(x => x.Order)
            .ThenBy(x => x.Id)
            .Select(PlanStepDto.From)];

    /// <summary>Создать с id от клиента или обновить — идемпотентно, для офлайн-очереди.</summary>
    public async Task<PlanStepDto> UpsertPlanStepAsync(Guid id, SavePlanStepRequest r, CancellationToken ct)
    {
        var step = await repository.GetPlanStepAsync(id, ct);
        if (step is null)
        {
            step = PlanStep.Create(r.Title, r.Order, r.CreatedOn ?? await clock.TodayAsync(ct), id);
            repository.Add(step);
        }

        step.Update(r.Title, r.Note, r.Order, r.DoneOn);
        await unitOfWork.SaveChangesAsync(ct);
        return PlanStepDto.From(step);
    }

    public async Task<bool> DeletePlanStepAsync(Guid id, CancellationToken ct)
    {
        if (await repository.GetPlanStepAsync(id, ct) is not { } step)
            return false;
        repository.Remove(step);
        await unitOfWork.SaveChangesAsync(ct);
        return true;
    }

    private async Task<IdeaDto?> ModifyIdeaAsync(Guid id, Action<Idea, DateOnly> change, CancellationToken ct)
    {
        if (await repository.GetIdeaAsync(id, ct) is not { } idea)
            return null;
        change(idea, await clock.TodayAsync(ct));
        await unitOfWork.SaveChangesAsync(ct);
        return IdeaDto.From(idea);
    }

    private static string Fmt(DateOnly day) => day.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
}
