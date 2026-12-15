using MySqlConnector;

public sealed record StandEvent(Guid Id, DateTimeOffset At, string Action,
    string Status, string Message, string State);

public sealed class EventJournal
{
    private readonly string? connectionString;
    private readonly Queue<StandEvent> entries = new();

    public EventJournal(IConfiguration config)
    {
        var host = config["Journal:Host"];
        if (string.IsNullOrWhiteSpace(host)) return;

        connectionString = new MySqlConnectionStringBuilder
        {
            Server = host,
            Database = "stand16",
            UserID = "stand16",
            Password = config["Journal:Password"] ?? throw new InvalidOperationException("Set Journal__Password."),
            ConnectionTimeout = 5,
        }.ConnectionString;
    }

    public async Task InitializeAsync()
    {
        if (connectionString is null) return;
        await using var connection = new MySqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS stand_events (
                id CHAR(36) NOT NULL PRIMARY KEY,
                at_utc DATETIME(6) NOT NULL,
                action_text VARCHAR(100) NOT NULL,
                status_text VARCHAR(100) NOT NULL,
                message_text VARCHAR(300) NOT NULL,
                state_code VARCHAR(12) NOT NULL
            ) CHARACTER SET utf8mb4
            """;
        await command.ExecuteNonQueryAsync();
    }

    public async Task AddAsync(StandEvent entry, CancellationToken token)
    {
        if (connectionString is null)
        {
            lock (entries)
            {
                if (entries.Count == 100) entries.Dequeue();
                entries.Enqueue(entry);
            }
            return;
        }

        await using var connection = new MySqlConnection(connectionString);
        await connection.OpenAsync(token);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO stand_events (id, at_utc, action_text, status_text, message_text, state_code)
            VALUES (@id, @at, @action, @status, @message, @state)
            ON DUPLICATE KEY UPDATE id = id
            """;
        command.Parameters.AddWithValue("@id", entry.Id);
        command.Parameters.AddWithValue("@at", entry.At.UtcDateTime);
        command.Parameters.AddWithValue("@action", entry.Action);
        command.Parameters.AddWithValue("@status", entry.Status);
        command.Parameters.AddWithValue("@message", entry.Message);
        command.Parameters.AddWithValue("@state", entry.State);
        await command.ExecuteNonQueryAsync(token);
    }

    public async Task<IReadOnlyList<StandEvent>> ReadAsync(CancellationToken token)
    {
        if (connectionString is null)
        {
            lock (entries) return entries.Reverse().Take(30).ToArray();
        }

        await using var connection = new MySqlConnection(connectionString);
        await connection.OpenAsync(token);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, at_utc, action_text, status_text, message_text, state_code
            FROM stand_events ORDER BY at_utc DESC, id LIMIT 30
            """;
        await using var reader = await command.ExecuteReaderAsync(token);
        var events = new List<StandEvent>();
        while (await reader.ReadAsync(token))
        {
            events.Add(new StandEvent(reader.GetGuid(0),
                new DateTimeOffset(DateTime.SpecifyKind(reader.GetDateTime(1), DateTimeKind.Utc)),
                reader.GetString(2), reader.GetString(3), reader.GetString(4), reader.GetString(5)));
        }
        return events;
    }
}
