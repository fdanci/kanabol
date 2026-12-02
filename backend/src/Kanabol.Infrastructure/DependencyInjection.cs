using Kanabol.Application.Abstractions;
using Kanabol.Application.Features.Chat;
using Kanabol.Application.Features.Search;
using Kanabol.Application.Features.Settings;
using Kanabol.Infrastructure.Alerts;
using Kanabol.Infrastructure.Authentication;
using Kanabol.Infrastructure.Chat;
using Kanabol.Infrastructure.Configuration;
using Kanabol.Infrastructure.Embeddings;
using Kanabol.Infrastructure.Persistence;
using Kanabol.Infrastructure.Persistence.Interceptors;
using Kanabol.Infrastructure.Search;
using Kanabol.Infrastructure.Storage;
using Kanabol.Infrastructure.Time;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Kanabol.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddValidatedOptions<JwtOptions>(configuration, JwtOptions.SectionName);
        services.AddValidatedOptions<StorageOptions>(configuration, StorageOptions.SectionName)
            .Validate(
                storage => StorageOptions.ExtensionsIn(storage.AllowedExtensions).Count > 0,
                "Storage:AllowedExtensions needs at least one extension, separated by commas.")

            // Bound to one value, a list by index (__0, __1) would be dropped without a word.
            .Validate(
                _ => !configuration.GetSection($"{StorageOptions.SectionName}:{nameof(StorageOptions.AllowedExtensions)}").GetChildren().Any(),
                "Storage:AllowedExtensions is one value separated by commas, such as Storage__AllowedExtensions=pdf,png, not a list by index.");
        services.AddValidatedOptions<AdminOptions>(configuration, AdminOptions.SectionName)
            .Validate(
                admin => string.IsNullOrEmpty(admin.InitialPassword)
                    || admin.InitialPassword.Length >= AdminOptions.MinimumPasswordLength,
                $"Admin:InitialPassword must have at least {AdminOptions.MinimumPasswordLength} characters.");
        services.AddValidatedOptions<DatabaseOptions>(configuration, DatabaseOptions.SectionName)
            .Configure(options => options.ConnectionString = configuration.GetConnectionString("Default"));
        services.AddValidatedOptions<AlertsOptions>(configuration, AlertsOptions.SectionName)
            .Validate(
                alerts => alerts.OverdueCheckInterval >= AlertsOptions.MinimumInterval,
                $"Alerts:OverdueCheckInterval must be at least {AlertsOptions.MinimumInterval}.")
            .Validate(
                alerts => alerts.OverdueCheckInterval <= AlertsOptions.MaximumInterval,
                $"Alerts:OverdueCheckInterval must be at most {AlertsOptions.MaximumInterval}.");
        services.AddValidatedOptions<ScheduleOptions>(configuration, ScheduleOptions.SectionName)
            .Validate(
                schedule => ScheduleOptions.IsAKnownZone(schedule.TimeZone),
                "Schedule:TimeZone has to be a time zone this system knows, such as Europe/Bucharest.");
        services.AddValidatedOptions<AuthOptions>(configuration, AuthOptions.SectionName)
            .Validate(
                auth => auth.RefreshTokenCleanupInterval >= AuthOptions.MinimumInterval,
                $"Auth:RefreshTokenCleanupInterval must be at least {AuthOptions.MinimumInterval}.")
            .Validate(
                auth => auth.RefreshTokenCleanupInterval <= AuthOptions.MaximumInterval,
                $"Auth:RefreshTokenCleanupInterval must be at most {AuthOptions.MaximumInterval}.");
        AddEmbeddingsOptions(services, configuration);
        AddChatOptions(services, configuration);

        services.AddSingleton<IClock, SystemClock>();
        services.AddSingleton<IPasswordHasher, PasswordHasher>();
        services.AddSingleton<ITokenService, JwtTokenService>();
        services.AddSingleton<IFileStorage, LocalFileStorage>();
        services.AddSingleton<IAttachmentRules, StorageAttachmentRules>();

        // Azure only when the vectorization is on; off, nothing can reach a model (SPEC section 19.4). One client
        // for the app: the SDK's clients are safe to share, and each keeps its connections.
        services.AddSingleton<IEmbeddingModel>(provider =>
            provider.GetRequiredService<IOptions<EmbeddingsOptions>>().Value.Enabled
                ? new AzureEmbeddingModel(
                    provider.GetRequiredService<IOptions<EmbeddingsOptions>>(),
                    provider.GetRequiredService<IOptions<AzureEmbeddingsOptions>>())
                : new TurnedOffEmbeddingModel());

        // The same for the chat model: the Claude API only when the chat is on (SPEC section 20.6).
        services.AddSingleton<IChatModel>(provider =>
            provider.GetRequiredService<IOptions<ChatOptions>>().Value.Enabled
                ? new AnthropicChatModel(
                    provider.GetRequiredService<IOptions<ChatOptions>>(),
                    provider.GetRequiredService<IOptions<AnthropicChatOptions>>())
                : new TurnedOffChatModel());
        services.AddScoped<AuditingInterceptor>();
        services.AddScoped<DomainEventsInterceptor>();

        services.AddDbContext<AppDbContext>((provider, options) => options
            // A restart of PostgreSQL leaves the pool's connections dead, and the first command on each failed
            // with 57P01: the strategy runs the operation again on another one (SPEC section 5.3).
            // UseVector() maps pgvector's types, and makes EF build its own NpgsqlDataSource for them, with its
            // own pool: NpgsqlConnection.ClearAllPools() no longer reaches the API's connections.
            .UseNpgsql(configuration.GetConnectionString("Default"), npgsql => npgsql.EnableRetryOnFailure().UseVector())
            .UseSnakeCaseNamingConvention()
            .AddInterceptors(
                provider.GetRequiredService<AuditingInterceptor>(),
                provider.GetRequiredService<DomainEventsInterceptor>())

            // Warns that children of an archived task or project can outlive the filter on their parent.
            // That's the plan: they're read through their parent, and they stay when it's archived.
            .ConfigureWarnings(warnings => warnings.Ignore(
                CoreEventId.PossibleIncorrectRequiredNavigationWithQueryFilterInteractionWarning)));
        services.AddScoped<IAppDbContext>(provider => provider.GetRequiredService<AppDbContext>());
        services.AddScoped<ITaskNumbers, TaskNumbers>();
        services.AddScoped<ITaskSearch, TaskSearch>();
        services.AddScoped<ICallTotals, CallTotals>();
        services.AddScoped<DatabaseSeeder>();
        services.AddHostedService<DatabaseInitializer>();

        // After DatabaseInitializer: hosted services start one after another, so the first runs find the database migrated.
        services.AddHostedService<OverdueTasksWorker>();
        services.AddHostedService<RefreshTokensCleanupWorker>();
        services.AddHostedService<EmbeddingsWorker>();

        return services;
    }

    // Checked only when the vectorization is on, so a machine without the keys starts (SPEC section 19.4). On, the
    // model needs its price (section 23.3), as it needs its key. The messages name the setting, never its value:
    // the key would end up in the log of a failed start.
    private static void AddEmbeddingsOptions(IServiceCollection services, IConfiguration configuration)
    {
        const string WhenOn = "when Embeddings:Enabled is true";
        services.AddValidatedOptions<EmbeddingsOptions>(configuration, EmbeddingsOptions.SectionName)
            .Validate(
                embeddings => !embeddings.Enabled || !string.IsNullOrWhiteSpace(embeddings.Model),
                $"Embeddings:Model is needed {WhenOn}: the name of the model the deployment runs, such as text-embedding-3-small.")
            .Validate(
                embeddings => !embeddings.Enabled || embeddings.UsdPerMillionTokens > 0,
                $"Embeddings:UsdPerMillionTokens is needed {WhenOn}, above 0: what a million tokens cost, in dollars, from the provider's price page.")
            .Validate(
                embeddings => !embeddings.Enabled
                    || (embeddings.Interval >= EmbeddingsOptions.MinimumInterval && embeddings.Interval <= EmbeddingsOptions.MaximumInterval),
                $"Embeddings:Interval must be between {EmbeddingsOptions.MinimumInterval} and {EmbeddingsOptions.MaximumInterval}.")
            .Validate(
                embeddings => !embeddings.Enabled || embeddings.BatchSize is >= 1 and <= EmbeddingsOptions.MaximumBatchSize,
                $"Embeddings:BatchSize must be between 1 and {EmbeddingsOptions.MaximumBatchSize}.");
        services.AddValidatedOptions<AzureEmbeddingsOptions>(configuration, AzureEmbeddingsOptions.SectionName)
            .Validate<IOptions<EmbeddingsOptions>>(
                (azure, embeddings) => !embeddings.Value.Enabled || AzureEmbeddingsOptions.IsAnAllowedAddress(azure.Endpoint),
                $"Embeddings:Azure:Endpoint is needed {WhenOn}, as an https address, or an http one on this machine.")
            .Validate<IOptions<EmbeddingsOptions>>(
                (azure, embeddings) => !embeddings.Value.Enabled || !string.IsNullOrWhiteSpace(azure.Deployment),
                $"Embeddings:Azure:Deployment is needed {WhenOn}: the name the deployment was given in Azure.")
            .Validate<IOptions<EmbeddingsOptions>>(
                (azure, embeddings) => !embeddings.Value.Enabled || !string.IsNullOrWhiteSpace(azure.ApiKey),
                $"Embeddings:Azure:ApiKey is needed {WhenOn}.");
    }

    // Checked only when the chat is on, so a machine without the model's key starts (SPEC section 20.6). On, it
    // needs the vectorization on too, since the chat answers from what the search finds, the model's four prices,
    // its prompt cache's included (section 23.3), and the monthly limit (section 23.5). The messages name the
    // setting, never its value.
    private static void AddChatOptions(IServiceCollection services, IConfiguration configuration)
    {
        const string WhenOn = "when Chat:Enabled is true";
        services.AddValidatedOptions<ChatOptions>(configuration, ChatOptions.SectionName)
            .Validate<IOptions<EmbeddingsOptions>>(
                (chat, embeddings) => !chat.Enabled || embeddings.Value.Enabled,
                $"Embeddings:Enabled must be true {WhenOn}: the chat answers from what the search finds.")
            .Validate(
                chat => !chat.Enabled || !string.IsNullOrWhiteSpace(chat.Model),
                $"Chat:Model is needed {WhenOn}: the id of the chat model, such as claude-opus-5-5.")
            .Validate(
                chat => !chat.Enabled || chat.InputUsdPerMillionTokens > 0,
                $"Chat:InputUsdPerMillionTokens is needed {WhenOn}, above 0: what a million tokens the model reads outside its prompt cache cost, in dollars, from the provider's price page.")
            .Validate(
                chat => !chat.Enabled || chat.OutputUsdPerMillionTokens > 0,
                $"Chat:OutputUsdPerMillionTokens is needed {WhenOn}, above 0: what a million tokens the model writes cost, in dollars, from the provider's price page.")
            .Validate(
                chat => !chat.Enabled || chat.CacheWriteUsdPerMillionTokens > 0,
                $"Chat:CacheWriteUsdPerMillionTokens is needed {WhenOn}, above 0: what a million tokens written into the model's prompt cache for five minutes cost, in dollars, from the provider's price page.")
            .Validate(
                chat => !chat.Enabled || chat.CacheReadUsdPerMillionTokens > 0,
                $"Chat:CacheReadUsdPerMillionTokens is needed {WhenOn}, above 0: what a million tokens read from the model's prompt cache cost, in dollars, from the provider's price page.")
            .Validate(
                chat => !chat.Enabled || chat.MonthlyLimitUsd > 0,
                $"Chat:MonthlyLimitUsd is needed {WhenOn}, above 0: the most the calls to the models may cost in a calendar month, in dollars.")
            .Validate(
                chat => !chat.Enabled || chat.MaxToolRounds is >= 1 and <= ChatOptions.MaximumToolRounds,
                $"Chat:MaxToolRounds must be between 1 and {ChatOptions.MaximumToolRounds}.")
            .Validate(
                chat => !chat.Enabled
                    || chat.MaxAnswerTokens is >= ChatOptions.MinimumAnswerTokens and <= ChatOptions.MaximumAnswerTokens,
                $"Chat:MaxAnswerTokens must be between {ChatOptions.MinimumAnswerTokens} and {ChatOptions.MaximumAnswerTokens}.")
            .Validate(
                chat => !chat.Enabled || (chat.Timeout >= ChatOptions.MinimumTimeout && chat.Timeout <= ChatOptions.MaximumTimeout),
                $"Chat:Timeout must be between {ChatOptions.MinimumTimeout} and {ChatOptions.MaximumTimeout}.");
        services.AddValidatedOptions<AnthropicChatOptions>(configuration, AnthropicChatOptions.SectionName)
            .Validate<IOptions<ChatOptions>>(
                (anthropic, chat) => !chat.Value.Enabled || ModelEndpoint.IsAllowed(anthropic.Endpoint),
                $"Chat:Anthropic:Endpoint must be an https address, or an http one on this machine, {WhenOn}.")
            .Validate<IOptions<ChatOptions>>(
                (anthropic, chat) => !chat.Value.Enabled || !string.IsNullOrWhiteSpace(anthropic.ApiKey),
                $"Chat:Anthropic:ApiKey is needed {WhenOn}.");
    }

    private static OptionsBuilder<TOptions> AddValidatedOptions<TOptions>(
        this IServiceCollection services,
        IConfiguration configuration,
        string sectionName)
        where TOptions : class =>
        services.AddOptions<TOptions>()
            .Bind(configuration.GetSection(sectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
}
