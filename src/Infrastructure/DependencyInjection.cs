using Application.Abstractions;
using Application.Domino;
using Infrastructure.Domino;
using Infrastructure.Options;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<DominoOptions>()
            .Bind(configuration.GetSection(DominoOptions.SectionName))
            .Validate(options => options.PlayerEndpoints.Length == 4, "Domino:PlayerEndpoints must contain exactly four endpoints.")
            .Validate(options => options.PlayerTimeoutSeconds > 0, "Domino:PlayerTimeoutSeconds must be greater than zero.")
            .Validate(options => options.BatchTimeoutSeconds > 0, "Domino:BatchTimeoutSeconds must be greater than zero.")
            .Validate(options => !string.IsNullOrWhiteSpace(options.GameLogPath), "Domino:GameLogPath is required.")
            .ValidateOnStart();

        services.AddHttpClient(PlayerHttpClientFactory.HttpClientName, (serviceProvider, client) =>
        {
            DominoOptions options = serviceProvider.GetRequiredService<IOptions<DominoOptions>>().Value;
            client.Timeout = TimeSpan.FromSeconds(options.PlayerTimeoutSeconds);
            client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        });
        services.AddSingleton<IPlayerClientFactory, PlayerHttpClientFactory>();
        services.AddSingleton<IDominoRandomizer, RandomDominoRandomizer>();
        services.AddSingleton(serviceProvider =>
            new GameFileLoggerProvider(serviceProvider.GetRequiredService<IOptions<DominoOptions>>().Value.GameLogPath));
        services.AddSingleton<ILoggerProvider>(serviceProvider => serviceProvider.GetRequiredService<GameFileLoggerProvider>());
        services.AddSingleton<LoggingGameEventSink>();
        services.AddSingleton<IGameLog>(serviceProvider => serviceProvider.GetRequiredService<LoggingGameEventSink>());
        services.AddSingleton<IGameEventSink>(serviceProvider => serviceProvider.GetRequiredService<LoggingGameEventSink>());
        services.AddSingleton<IGameStatisticsWriter, GameStatisticsWriter>();
        services.AddSingleton<IGameRecordWriter>(serviceProvider =>
        {
            string? path = serviceProvider.GetRequiredService<IOptions<DominoOptions>>().Value.GameRecordPath;
            return string.IsNullOrWhiteSpace(path) ? NullGameRecordWriter.Instance : new JsonLinesGameRecordWriter(path);
        });
        services.AddSingleton(serviceProvider =>
        {
            DominoOptions options = serviceProvider.GetRequiredService<IOptions<DominoOptions>>().Value;
            return new DominoBatchSettings(
                options.PlayerEndpoints,
                TimeSpan.FromSeconds(options.BatchTimeoutSeconds),
                options.AllowedPlayerHosts.Length == 0 ? DominoOptions.DefaultAllowedPlayerHosts.ToArray() : options.AllowedPlayerHosts);
        });
        services.AddSingleton<DominoBatchService>();

        return services;
    }
}
