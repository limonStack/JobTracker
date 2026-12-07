using System.Net;
using JobTracker.Application.Notes;
using JobTracker.Domain.Notes;

namespace JobTracker.IntegrationTests;

public sealed class NotesApiTests : IDisposable
{
    private readonly JobTrackerApiFactory _factory = new();
    private readonly HttpClient _client;

    public NotesApiTests() => _client = _factory.CreateClient();

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    private async Task<IdeaDto> CreateIdeaAsync(string title) =>
        await (await _client.PostJsonAsync("/api/ideas", new CreateIdeaRequest(title))).ReadAsync<IdeaDto>();

    private async Task<List<IdeaDto>> IdeasAsync() =>
        await (await _client.GetAsync("/api/ideas")).ReadAsync<List<IdeaDto>>();

    [Fact]
    public async Task Ideas_CreateUpdateStatus_Delete()
    {
        var idea = await CreateIdeaAsync("Outbox в pet-проекте");
        Assert.Equal(IdeaStatus.New, idea.Status);

        var updated = await (await _client.PutJsonAsync($"/api/ideas/{idea.Id}",
            new UpdateIdeaRequest("Outbox", "через Channel", "JobTracker", "#q12.18"))).ReadAsync<IdeaDto>();
        Assert.Equal(("Outbox", "JobTracker", "12.18"), (updated.Title, updated.Project, updated.Question));

        var done = await (await _client.PutJsonAsync($"/api/ideas/{idea.Id}/status", new ChangeIdeaStatusRequest(IdeaStatus.Done))).ReadAsync<IdeaDto>();
        Assert.NotNull(done.DoneOn);

        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"/api/ideas/{idea.Id}")).StatusCode);
        Assert.Empty(await IdeasAsync());
    }

    /// <summary>Заметки — без статусов: свежие сверху, в один день — позже записанная выше.</summary>
    [Fact]
    public async Task Notes_NewestFirst_StatusIgnored()
    {
        await _client.PutJsonAsync($"/api/ideas/{Guid.CreateVersion7()}", new UpdateIdeaRequest("старая", null, null, null, new DateOnly(2026, 11, 1)));
        var done = await CreateIdeaAsync("сегодня, раньше");
        await CreateIdeaAsync("сегодня, позже");
        await _client.PutJsonAsync($"/api/ideas/{done.Id}/status", new ChangeIdeaStatusRequest(IdeaStatus.Done));

        Assert.Equal(["сегодня, позже", "сегодня, раньше", "старая"], (await IdeasAsync()).Select(x => x.Title));
    }

    [Fact]
    public async Task Notes_ExportMarkdown_FlatList()
    {
        var idea = await CreateIdeaAsync("Outbox");
        await _client.PutJsonAsync($"/api/ideas/{idea.Id}", new UpdateIdeaRequest("Outbox", "строка 1\nстрока 2", "JobTracker", "12.18"));

        var md = await (await _client.GetAsync("/api/ideas/export.md")).Content.ReadAsStringAsync();

        Assert.StartsWith("# Заметки — ", md, StringComparison.Ordinal);
        Assert.Contains("- **Outbox** · проект: JobTracker · вопрос 12.18", md, StringComparison.Ordinal);
        Assert.Contains("  строка 2", md, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Ideas_StatusOfUnknown_Returns404_EmptyTitle_Returns400()
    {
        Assert.Equal(HttpStatusCode.NotFound,
            (await _client.PutJsonAsync($"/api/ideas/{Guid.NewGuid()}/status", new ChangeIdeaStatusRequest(IdeaStatus.Done))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.PostJsonAsync("/api/ideas", new CreateIdeaRequest(" "))).StatusCode);
    }

    /// <summary>Офлайн-очередь: идея создаётся в браузере со своим id; повтор того же PUT не создаёт дубль.</summary>
    [Fact]
    public async Task Ideas_PutWithClientId_CreatesOnce_KeepsOfflineDates()
    {
        var id = Guid.CreateVersion7();
        var request = new UpdateIdeaRequest("Outbox", "заметка", "JobTracker", "12.18", new DateOnly(2026, 11, 1));

        await _client.PutJsonAsync($"/api/ideas/{id}", request);
        var again = await (await _client.PutJsonAsync($"/api/ideas/{id}", request)).ReadAsync<IdeaDto>();
        var done = await (await _client.PutJsonAsync($"/api/ideas/{id}/status",
            new ChangeIdeaStatusRequest(IdeaStatus.Done, new DateOnly(2026, 11, 2)))).ReadAsync<IdeaDto>();

        Assert.Equal((id, new DateOnly(2026, 11, 1)), (again.Id, again.CreatedOn));
        Assert.Equal(new DateOnly(2026, 11, 2), done.DoneOn);
        Assert.Single(await IdeasAsync());
    }

    [Fact]
    public async Task Highlights_PutWithClientId_CreatesOnce()
    {
        var id = Guid.CreateVersion7();
        var request = new SaveHighlightRequest("07-architecture", "Single Responsibility", "", "", 10, HighlightColor.Green);

        await _client.PutJsonAsync($"/api/highlights/{id}", request);
        await _client.PutJsonAsync($"/api/highlights/{id}", request with { Color = HighlightColor.Pink });

        var list = await (await _client.GetAsync("/api/highlights")).ReadAsync<List<HighlightDto>>();
        Assert.Equal([(id, HighlightColor.Pink)], list.Select(h => (h.Id, h.Color)));
    }

    [Fact]
    public async Task Export_ContainsAllUserData()
    {
        await CreateIdeaAsync("Outbox");
        await _client.PostJsonAsync("/api/applications",
            new JobTracker.Application.Applications.SaveApplicationRequest("ACME", new DateOnly(2026, 10, 1), null, null));

        using var json = System.Text.Json.JsonDocument.Parse(await (await _client.GetAsync("/api/export")).Content.ReadAsStringAsync());
        var root = json.RootElement;

        Assert.Equal(1, root.GetProperty("applications").GetArrayLength());
        Assert.Equal(1, root.GetProperty("ideas").GetArrayLength());
        Assert.True(root.GetProperty("study").TryGetProperty("settings", out _));
        Assert.True(root.TryGetProperty("highlights", out _));
    }

    /// <summary>План обучения: шаги создаёт офлайн-очередь (PUT с id), повтор не плодит дублей; порядок — по Order.</summary>
    [Fact]
    public async Task Plan_PutWithClientId_Idempotent_OrderedByOrder_InSyncSnapshot()
    {
        var aws = Guid.CreateVersion7();
        var book = Guid.CreateVersion7();
        var request = new SavePlanStepRequest("Курс по AWS", "", 2, CreatedOn: new DateOnly(2026, 12, 1));

        await _client.PutJsonAsync($"/api/plan/{aws}", request);
        await _client.PutJsonAsync($"/api/plan/{aws}", request);
        await _client.PutJsonAsync($"/api/plan/{book}", new SavePlanStepRequest("Книга по архитектуре", null, 1));
        var done = await (await _client.PutJsonAsync($"/api/plan/{aws}",
            request with { DoneOn = new DateOnly(2026, 12, 5) })).ReadAsync<PlanStepDto>();

        Assert.Equal((new DateOnly(2026, 12, 1), (DateOnly?)new DateOnly(2026, 12, 5)), (done.CreatedOn, done.DoneOn));
        var list = await (await _client.GetAsync("/api/plan")).ReadAsync<List<PlanStepDto>>();
        Assert.Equal(["Книга по архитектуре", "Курс по AWS"], list.Select(x => x.Title));

        using var json = System.Text.Json.JsonDocument.Parse(await (await _client.GetAsync("/api/sync")).Content.ReadAsStringAsync());
        Assert.Equal(2, json.RootElement.GetProperty("plan").GetArrayLength());

        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"/api/plan/{aws}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.DeleteAsync($"/api/plan/{aws}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await _client.PutJsonAsync($"/api/plan/{Guid.CreateVersion7()}", new SavePlanStepRequest(" ", null, 1))).StatusCode);
    }

    [Fact]
    public async Task Highlights_CreateRecolorDelete()
    {
        var created = await (await _client.PostJsonAsync("/api/highlights",
            new SaveHighlightRequest("07-architecture", "Single Responsibility", "SOLID: ", " — один повод", 120, HighlightColor.Yellow)))
            .ReadAsync<HighlightDto>();

        var recolored = await (await _client.PutJsonAsync($"/api/highlights/{created.Id}",
            new SaveHighlightRequest("07-architecture", created.Text, created.Prefix, created.Suffix, created.Start, HighlightColor.Pink)))
            .ReadAsync<HighlightDto>();
        Assert.Equal(HighlightColor.Pink, recolored.Color);

        var list = await (await _client.GetAsync("/api/highlights")).ReadAsync<List<HighlightDto>>();
        Assert.Equal([recolored], list);

        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"/api/highlights/{created.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.DeleteAsync($"/api/highlights/{created.Id}")).StatusCode);
    }
}
