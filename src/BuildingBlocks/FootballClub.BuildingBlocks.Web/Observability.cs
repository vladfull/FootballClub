using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace FootballClub.BuildingBlocks.Web;

/// <summary>Спостережуваність сервісів: JSON-журнали, метрики Prometheus, трасування OpenTelemetry.</summary>
public static class Observability
{
    /// <summary>Префікс власних метрів і джерел трасування.</summary>
    public const string Prefix = "FootballClub.*";

    /// <summary>
    /// Категорії журналу, обмежені рівнем <c>Warning</c>: на рівні <c>Information</c> вони пишуть URL із query (зокрема <c>access_token</c>
    /// для SignalR), SQL та адреси викликів, тобто можуть містити персональні дані.
    /// </summary>
    public static readonly IReadOnlyList<string> QuietCategories =
        ["Microsoft.AspNetCore", "Microsoft.EntityFrameworkCore.Database.Command", "System.Net.Http.HttpClient", "Yarp"];

    /// <summary>
    /// Налаштовує JSON-журнали, метрики й трасування. Експорт трас і журналів по OTLP вмикається, лише якщо задано
    /// <c>OTEL_EXPORTER_OTLP_ENDPOINT</c>.
    /// </summary>
    /// <param name="builder">Будівник застосунку.</param>
    /// <param name="serviceName">Назва сервісу в метриках і трасах.</param>
    /// <returns>Той самий будівник.</returns>
    public static WebApplicationBuilder AddObservability(this WebApplicationBuilder builder, string serviceName)
    {
        var otlp = !string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]);
        builder.Logging.ClearProviders();
        builder.Logging.AddJsonConsole(o => { o.IncludeScopes = true; o.UseUtcTimestamp = true; });
        foreach (var category in QuietCategories) builder.Logging.AddFilter(category, LogLevel.Warning);
        builder.Logging.AddFilter("Microsoft.Hosting.Lifetime", LogLevel.Information);

        var otel = builder.Services.AddOpenTelemetry()
            .ConfigureResource(r => r.AddService(serviceName, serviceInstanceId: Environment.MachineName))
            .WithMetrics(m =>
            {
                m.AddAspNetCoreInstrumentation().AddHttpClientInstrumentation().AddRuntimeInstrumentation()
                    .AddMeter(Prefix).AddPrometheusExporter();
                if (otlp && builder.Configuration.GetValue<bool>("Observability:OtlpMetrics")) m.AddOtlpExporter();
            })
            .WithTracing(t =>
            {
                t.AddAspNetCoreInstrumentation(o => o.Filter = ctx => !IsProbe(ctx.Request.Path))
                    .AddHttpClientInstrumentation()
                    .AddSource("Npgsql", Prefix);
                if (otlp) t.AddOtlpExporter();
            });
        if (otlp) otel.WithLogging(l => l.AddOtlpExporter(), o => o.IncludeScopes = true);
        var state = new ShutdownState();
        builder.Services.AddSingleton(state);
        builder.Services.AddHealthChecks().AddDependencyChecks(builder.Configuration, state);
        return builder;
    }

    /// <summary>
    /// Відкриває <c>/metrics</c> для Prometheus. Якщо задано <c>Observability:MetricsPort</c>, ендпоїнт відповідає лише на цьому
    /// (внутрішньому) порту; без нього — лише в середовищі Development.
    /// </summary>
    /// <param name="app">Застосунок.</param>
    /// <returns>Той самий застосунок.</returns>
    public static WebApplication MapObservability(this WebApplication app)
    {
        var port = app.Configuration.GetValue<int?>("Observability:MetricsPort");
        if (port is null && !app.Environment.IsDevelopment()) return app;
        app.UseOpenTelemetryPrometheusScrapingEndpoint(ctx =>
            ctx.Request.Path == "/metrics" && (port is null || ctx.Connection.LocalPort == port));
        return app;
    }

    private static bool IsProbe(PathString path) => path.StartsWithSegments("/health") || path.StartsWithSegments("/metrics");
}
