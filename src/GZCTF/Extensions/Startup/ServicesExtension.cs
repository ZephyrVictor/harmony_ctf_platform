using System.Net.Mime;
using GZCTF.Middlewares;
using GZCTF.Models.Internal;
using GZCTF.Repositories;
using GZCTF.Repositories.Interface;
using GZCTF.Services;
using GZCTF.Services.Cache;
using GZCTF.Services.Config;
using GZCTF.Services.Container;
using GZCTF.Services.CronJob;
using GZCTF.Services.Mail;
using GZCTF.Services.Scoring;
using GZCTF.Services.Token;
using GZCTF.Services.Transfer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.ResponseCompression;

namespace GZCTF.Extensions.Startup;

internal static class ServicesExtension
{
    extension(WebApplicationBuilder builder)
    {
        private void AddConfig<TConfig>()
            where TConfig : class
            => builder.Services.Configure<TConfig>(builder.Configuration.GetSection(typeof(TConfig).Name));

        internal void AddServiceConfigurations()
        {
            builder.AddConfig<EmailConfig>();
            builder.AddConfig<AccountPolicy>();
            builder.AddConfig<GlobalConfig>();
            builder.AddConfig<ManagedConfig>();
            builder.AddConfig<ContainerPolicy>();
            builder.AddConfig<ContainerProvider>();

            builder.Services.Configure<RegistrySet<RegistryConfig>>(builder.Configuration.GetSection("Registries"));

            var oldConfig = builder.Configuration.GetSection(nameof(RegistryConfig)).Get<RegistryConfig>();
            if (!string.IsNullOrWhiteSpace(oldConfig?.ServerAddress))
                // Add old config to new config set
                builder.Services.Configure<RegistrySet<RegistryConfig>>(set =>
                {
                    if (!set.TryAdd(oldConfig.ServerAddress, oldConfig))
                        set[oldConfig.ServerAddress] = oldConfig;
                });

            var forwardedOptions =
                builder.Configuration.GetSection(nameof(ForwardedOptions)).Get<ForwardedOptions>();
            builder.Services.Configure<ForwardedHeadersOptions>(options =>
            {
                // Default: process X-Forwarded-For and X-Forwarded-Proto
                options.ForwardedHeaders =
                    ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;

                if (forwardedOptions is not null)
                {
                    // Apply configured KnownProxies / KnownNetworks / ForwardedHeaders from config.
                    forwardedOptions.ToForwardedHeadersOptions(options);
                    // ToForwardedHeadersOptions copies ForwardedHeaders from the bound config object,
                    // which is None by default if the user only set KnownProxies. Restore the default
                    // so the middleware actually runs.
                    if (options.ForwardedHeaders == ForwardedHeaders.None)
                        options.ForwardedHeaders =
                            ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
                }

                // Kestrel on a dual-stack IPv6 socket reports IPv4 clients as IPv4-mapped IPv6
                // (e.g. ::ffff:101.6.22.82). IPAddress.Equals checks AddressFamily, so the IPv4
                // entry alone won't match. Add the mapped-v6 form for every IPv4 KnownProxy.
                foreach (var ip in options.KnownProxies
                             .Where(p => p.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                             .Select(p => p.MapToIPv6())
                             .ToList())
                    options.KnownProxies.Add(ip);
            });
        }

        internal void AddCustomServices()
        {
            builder.Services.AddCaptchaService(builder.Configuration);
            builder.Services.AddContainerService(builder.Configuration);

            builder.Services.AddScoped<IConfigService, ConfigService>();
            builder.Services.AddScoped<ITokenService, TokenService>();
            builder.Services.AddScoped<ILogRepository, LogRepository>();
            builder.Services.AddScoped<IBlobRepository, BlobRepository>();
            builder.Services.AddScoped<IPostRepository, PostRepository>();
            builder.Services.AddScoped<IGameRepository, GameRepository>();
            builder.Services.AddScoped<ITeamRepository, TeamRepository>();
            builder.Services.AddScoped<IApiTokenRepository, ApiTokenRepository>();
            builder.Services.AddScoped<IContainerRepository, ContainerRepository>();
            builder.Services.AddScoped<IGameEventRepository, GameEventRepository>();
            builder.Services.AddScoped<ICheatInfoRepository, CheatInfoRepository>();
            builder.Services.AddScoped<IGameNoticeRepository, GameNoticeRepository>();
            builder.Services.AddScoped<ISubmissionRepository, SubmissionRepository>();
            builder.Services.AddScoped<IGameInstanceRepository, GameInstanceRepository>();
            builder.Services.AddScoped<IGameChallengeRepository, GameChallengeRepository>();
            builder.Services.AddScoped<IParticipationRepository, ParticipationRepository>();
            builder.Services.AddScoped<IExerciseInstanceRepository, ExerciseInstanceRepository>();
            builder.Services.AddScoped<IExerciseChallengeRepository, ExerciseChallengeRepository>();
            builder.Services.AddScoped<IDivisionRepository, DivisionRepository>();

            // Extended scoring module
            builder.Services.AddScoped<IChallengeFlagRepository, ChallengeFlagRepository>();
            builder.Services.AddScoped<IChallengePenaltyRepository, ChallengePenaltyRepository>();
            builder.Services.AddScoped<ISubmissionRecordRepository, SubmissionRecordRepository>();
            builder.Services.AddScoped<ITicketRepository, TicketRepository>();
            builder.Services.AddScoped<IBigScreenEventRepository, BigScreenEventRepository>();
            builder.Services.AddScoped<ICompetitionSettingRepository, CompetitionSettingRepository>();
            builder.Services.AddScoped<IChallengeTrackRepository, ChallengeTrackRepository>();
            builder.Services.AddScoped<IChallengeLevelConfigRepository, ChallengeLevelConfigRepository>();
            builder.Services.AddScoped<IChallengeLockStateRepository, ChallengeLockStateRepository>();
            builder.Services.AddScoped<IChallengeTrackLevelBanStateRepository, ChallengeTrackLevelBanStateRepository>();
            builder.Services.AddScoped<IChallengeCooldownRepository, ChallengeCooldownRepository>();
            builder.Services.AddScoped<ISubmissionQuotaRepository, SubmissionQuotaRepository>();
            builder.Services.AddScoped<ChallengeScoreService>();
            builder.Services.AddScoped<ScoringService>();
            builder.Services.AddScoped<SubmissionQuotaService>();
            builder.Services.AddScoped<ScoreboardSnapshotService>();
            builder.Services.AddScoped<CompetitionSettingsService>();

            builder.Services.AddScoped<ExcelHelper>();
            builder.Services.AddScoped<GameExportService>();
            builder.Services.AddScoped<GameImportService>();
            builder.Services.AddScoped<Services.Import.FlagImportService>();

            builder.Services.AddChannel<Submission>();
            builder.Services.AddChannel<CacheRequest>();
            builder.Services.AddSingleton<CacheHelper>();
            builder.Services.AddSingleton<IMailSender, MailSender>();

            builder.Services.AddHostedService<CacheMaker>();
            builder.Services.AddHostedService<FlagChecker>();
            builder.Services.AddHostedService<CronJobService>();
        }

        internal void AddWebServices()
        {
            builder.Services.AddRouting(options => options.LowercaseUrls = true);
            builder.Services.AddResponseCompression(options =>
            {
                options.Providers.Add<ZStandardCompressionProvider>();
                options.Providers.Add<BrotliCompressionProvider>();
                options.Providers.Add<GzipCompressionProvider>();
                options.MimeTypes = ResponseCompressionDefaults.MimeTypes.Concat(
                    [
                        // See others in ResponseCompressionDefaults.MimeTypes
                        MediaTypeNames.Application.Pdf
                    ]
                );
                options.EnableForHttps = true;
            });

            builder.Services.AddControllersWithViews().ConfigureApiBehaviorOptions(options =>
            {
                options.InvalidModelStateResponseFactory = InvalidModelStateHandler;
            }).AddDataAnnotationsLocalization(options =>
            {
                options.DataAnnotationLocalizerProvider = (_, factory) =>
                    factory.Create(typeof(Resources.Program));
            }).AddJsonOptions(options =>
            {
                options.JsonSerializerOptions.ConfigCustomSerializerOptions();
            });
            builder.Services.AddResponseCaching();
        }

        internal void AddDevelopmentServices()
        {
            if (!builder.Environment.IsDevelopment())
                return;

            builder.Services.AddOpenApiDocument(settings =>
            {
                settings.DocumentName = "v1";
                settings.Version = "v1";
                settings.Title = "GZCTF Server API";
                settings.Description = "GZCTF Server API Document";
                settings.UseControllerSummaryAsTagDescription = true;
                settings.SchemaSettings.TypeMappers.Add(new OpenApiDateTimeOffsetToUIntMapper());
                settings.SchemaSettings.TypeMappers.Add(new OpenApiIPAddressToStringMapper());
                settings.SchemaSettings.ReflectionService = new GenericsSystemTextJsonReflectionService();
            });
        }
    }
}
