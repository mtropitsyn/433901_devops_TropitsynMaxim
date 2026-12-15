using System.Text.Json;
using Confluent.Kafka;
using MySqlConnector;

public sealed class StandEventBus(IConfiguration configuration) : IDisposable
{
    private readonly IProducer<string, string> producer = new ProducerBuilder<string, string>(new ProducerConfig
    {
        BootstrapServers = configuration["Kafka:BootstrapServers"],
        EnableIdempotence = true,
        AllowAutoCreateTopics = false,
        MessageTimeoutMs = 5000,
    }).Build();

    public async Task PublishAsync(StandEvent entry, CancellationToken token) =>
        await producer.ProduceAsync(configuration["Kafka:Topic"] ?? "tropitsyn16-stand-events",
            new Message<string, string> { Key = entry.Id.ToString(), Value = JsonSerializer.Serialize(entry) }, token);

    public void Dispose() => producer.Dispose();
}

public sealed class StandEventConsumer(IConfiguration configuration, EventJournal journal,
    ILogger<StandEventConsumer> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken token)
    {
        await Task.Yield();
        while (!token.IsCancellationRequested)
        {
            try
            {
                using var consumer = new ConsumerBuilder<string, string>(new ConsumerConfig
                {
                    BootstrapServers = configuration["Kafka:BootstrapServers"],
                    GroupId = configuration["Kafka:GroupId"] ?? "tropitsyn16-stand-journal",
                    EnableAutoCommit = false,
                    AllowAutoCreateTopics = false,
                    AutoOffsetReset = AutoOffsetReset.Earliest,
                }).Build();
                consumer.Subscribe(configuration["Kafka:Topic"] ?? "tropitsyn16-stand-events");
                try
                {
                    while (!token.IsCancellationRequested)
                    {
                        var message = consumer.Consume(token);
                        StandEvent? entry = null;
                        try
                        {
                            entry = JsonSerializer.Deserialize<StandEvent>(message.Message.Value ?? "null");
                        }
                        catch (JsonException)
                        {
                            logger.LogWarning("Ignored invalid event at {Offset}.", message.TopicPartitionOffset);
                        }
                        if (entry is not null && entry.Id.ToString() == message.Message.Key)
                            await journal.AddAsync(entry, token);
                        consumer.Commit(message);
                    }
                }
                finally
                {
                    consumer.Close();
                }
            }
            catch (Exception error) when (error is KafkaException or MySqlException or TimeoutException)
            {
                logger.LogWarning(error, "Will retry reading the stand journal topic.");
                await Task.Delay(TimeSpan.FromSeconds(3), token);
            }
        }
    }
}
