using OpenTelemetry.Metrics;

if (args is ["--health-check"])
{
    using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
    try
    {
        using var response = await client.GetAsync("http://127.0.0.1:8080/health");
        Environment.ExitCode = response.IsSuccessStatusCode ? 0 : 1;
    }
    catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
    {
        Environment.ExitCode = 1;
    }
    return;
}

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton<EventJournal>();
builder.Services.AddOpenTelemetry().WithMetrics(metrics => metrics
    .AddMeter("Microsoft.AspNetCore.Hosting")
    .AddPrometheusExporter());

if (!string.IsNullOrWhiteSpace(builder.Configuration["Kafka:BootstrapServers"]))
{
    if (string.IsNullOrWhiteSpace(builder.Configuration["Journal:Host"]))
        throw new InvalidOperationException("Set Journal__Host when Kafka is enabled.");
    builder.Services.AddSingleton<StandEventBus>();
    builder.Services.AddHostedService<StandEventConsumer>();
}

var app = builder.Build();
await app.Services.GetRequiredService<EventJournal>().InitializeAsync();
app.UseDefaultFiles();
app.UseStaticFiles();
app.MapGet("/health", () => Results.Text("OK"));
app.MapPrometheusScrapingEndpoint();

app.MapGet("/api/events", async (EventJournal journal, CancellationToken token) =>
    await journal.ReadAsync(token));

app.MapPost("/api/actions/{action}", async (string action, EventJournal journal,
    IServiceProvider services, CancellationToken token) =>
{
    var status = action switch
    {
        "connect" => ("Подключение", "Стенд готов", "Установлена связь со стендом.", "ready"),
        "run" => ("Запуск проверки", "Проверка завершена", "Все этапы пройдены. Протокол сформирован.", "passed"),
        "fault" => ("Запуск проверки", "Проверка прервана", "Ошибка связи с модулем. Отклик не получен.", "failed"),
        "reset" => ("Сброс", "Ожидание подключения", "Состояние стенда сброшено.", "idle"),
        _ => default,
    };
    if (status.Item1 is null)
        return Results.BadRequest(new { message = "Неизвестная команда." });

    var entry = new StandEvent(Guid.NewGuid(), DateTimeOffset.UtcNow, status.Item1,
        status.Item2, status.Item3, status.Item4);
    if (services.GetService<StandEventBus>() is { } bus)
        await bus.PublishAsync(entry, token);
    else
        await journal.AddAsync(entry, token);

    return Results.Ok(entry);
});

app.Run();
