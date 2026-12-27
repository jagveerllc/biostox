using System.Text.Json;
using Biostox.Application.Ingestion;
using Biostox.Application.Markets;
using Biostox.Domain.Intelligence;
using Biostox.Domain.Markets;
using Biostox.Infrastructure.Ingestion;
using Biostox.Infrastructure.Intelligence;
using Jagveer.Platform.Runtime.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Biostox.Infrastructure.MarketData;

public static class CompanyFactsExtensions
{
    public static IServiceCollection AddBiostoxCompanyFacts(this IServiceCollection services, IConfiguration configuration, bool runsWorker)
    {
        services.AddScoped<ICompanyFactsReader, CompanyFactsReader>();
        var ingestion = configuration.GetSection(IngestionOptions.SectionName);
        if (runsWorker && ingestion.GetValue("Enabled", true) && ingestion.GetValue("Sources:Sec:Enabled", true)
            && SecSourceOptions.IsUserAgent(ingestion["Sources:Sec:UserAgent"]))
            services.AddHostedService<CompanyFactsWorker>();
        return services;
    }
}

/// <summary>
/// Refresh linked filers only. Uses the same identity, network guard and per-host pacing as SEC filings.
/// Successful and definitive empty responses advance <see cref="CompanyFactCache.CheckedAt"/>. Transient failures
/// leave that filer due for a later retry and go on with the next one. The run stops when the SEC asks for a pause or
/// refuses, or when <see cref="MaxFailuresInARow"/> filers fail one after the other. Failed responses never erase a good extract.
/// Not leased: run one worker replica.
/// </summary>
public sealed class CompanyFactsWorker(IServiceScopeFactory scopes, SourceClient http, IOptions<IngestionOptions> options,
    TimeProvider clock, ILogger<CompanyFactsWorker> logger) : BackgroundService
{
    /// <summary>So many failures in a row mean the server is down, not one filer's file.</summary>
    public const int MaxFailuresInARow = 3;

    private static readonly TimeSpan Pause = TimeSpan.FromMinutes(5);

    private readonly FailedTries _tries = new(clock, logger);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        var sec = settings.Sources.Sec;
        if (!settings.Enabled || !sec.Active)
            return;

        while (!stoppingToken.IsCancellationRequested)
        {
            var wait = Pause;
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<IntelligenceDbContext>();
                wait = await RefreshAsync(db, stoppingToken);
                _tries.Worked("refresh the companies' figures");
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _tries.Failed("refresh the companies' figures", ex);
            }
            await Task.Delay(wait, clock, stoppingToken);
        }
    }

    public async Task<TimeSpan> RefreshAsync(IntelligenceDbContext db, CancellationToken ct)
    {
        var sec = options.Value.Sources.Sec;
        var start = clock.GetUtcNow();
        var fresh = start - SecFilingsAdapter.Interval;
        var due = await db.Issuers.AsNoTracking()
            .Where(i => i.Cik != null && db.DevelopmentIssuers.Any(d => d.Symbol == i.Symbol)
                && !db.Set<CompanyFactCache>().Any(c => c.Cik == i.Cik && c.CheckedAt >= fresh))
            .Select(i => i.Cik!).Distinct().OrderBy(c => c).ToListAsync(ct);
        int attempted = 0, failed = 0, inARow = 0;
        foreach (var cik in due.Where(c => c == SecFilingsAdapter.Cik(c)))
        {
            ct.ThrowIfCancellationRequested();
            if (++attempted > IngestionSources.MaxPagesPerRun || clock.GetUtcNow() >= start + IngestionSources.MaxRunTime)
                return TimeSpan.FromMinutes(1);
            ReportedFact[] values;
            try
            {
                var url = $"{sec.BaseUrl.TrimEnd('/')}/api/xbrl/companyfacts/CIK{cik}.json";
                var body = await http.GetAsync("sec", "SEC Company Facts", url, "application/json", ct,
                    limits: SourceClient.Limits with { MaxBytes = 24 * 1024 * 1024 }, userAgent: sec.UserAgent);
                values = SecCompanyFacts.Parse(body, cik, DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime));
            }
            catch (SourceFetchException ex)
            {
                if (ex.Code != "http-404")
                    logger.LogWarning("SEC Company Facts for {Cik} could not be refreshed ({Code})", cik, ex.Code);
                // Only a definitive miss or an unusable extract should wait the full refresh interval.
                if (ex.RetryAfter is { } delay)
                    return delay < Pause ? Pause : delay > SourceState.MaxRetryAfter ? SourceState.MaxRetryAfter : delay;
                if (ex.Code is not ("http-404" or "invalid-response" or "refused"))
                {
                    failed++;
                    if (++inARow >= MaxFailuresInARow || ex.Code is "http-403" or "http-429")
                        return Pause;
                    continue;
                }
                values = [];
            }
            inARow = 0;
            await StoreAsync(db, cik, values, clock.GetUtcNow(), ct);
        }
        return failed > 0 ? Pause * 3 : SecFilingsAdapter.Interval;
    }

    /// <summary>One upsert: values replace the extract; no values only mark the filer checked.</summary>
    private static Task StoreAsync(IntelligenceDbContext db, string cik, ReportedFact[] values, DateTimeOffset now, CancellationToken ct)
    {
        if (values.Length == 0)
            return db.Database.ExecuteSqlAsync($"""
                INSERT INTO "CompanyFacts" ("Cik", "Facts", "RefreshedAt", "CheckedAt")
                VALUES ({cik}, '[]'::jsonb, NULL, {now})
                ON CONFLICT ("Cik") DO UPDATE SET "CheckedAt" = EXCLUDED."CheckedAt"
                """, ct);
        var json = JsonSerializer.Serialize(values);
        return db.Database.ExecuteSqlAsync($"""
            INSERT INTO "CompanyFacts" ("Cik", "Facts", "RefreshedAt", "CheckedAt")
            VALUES ({cik}, CAST({json} AS jsonb), {now}, {now})
            ON CONFLICT ("Cik") DO UPDATE
            SET "Facts" = EXCLUDED."Facts", "RefreshedAt" = EXCLUDED."RefreshedAt", "CheckedAt" = EXCLUDED."CheckedAt"
            """, ct);
    }
}
