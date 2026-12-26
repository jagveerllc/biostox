using Biostox.Application.Ingestion;
using Biostox.Domain.Intelligence;
using Biostox.Infrastructure.Intelligence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Biostox.Infrastructure.Ingestion;

/// <summary>
/// The tokens that ingestion may spend on AI a day (<c>Ingestion:Ai:MaxTokensPerDay</c>), for everything it asks a model:
/// enrichment and matches of names. They are the server's cost, not a workspace's.
/// </summary>
public sealed class IngestionAiBudget(IntelligenceDbContext db, IOptions<IngestionOptions> options, TimeProvider clock)
{
    /// <summary>What a call is assumed to use when the provider doesn't say: the text at three characters a token, and the longest answer.</summary>
    public static int Estimate(string instructions, string prompt, int maxOutputTokens) => (instructions.Length + prompt.Length) / 3 + maxOutputTokens;

    public async Task<bool> AllowsAsync(int tokens, CancellationToken cancellationToken)
    {
        var day = Today;
        var used = await db.IngestionAiUsage.AsNoTracking().Where(u => u.Day == day).Select(u => u.Tokens).FirstOrDefaultAsync(cancellationToken);
        return used + tokens <= options.Value.Ai.MaxTokensPerDay;
    }

    public Task SpendAsync(long tokens, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync(
            $"""
             INSERT INTO "IngestionAiUsage" ("Day", "Tokens", "Calls") VALUES ({Today}, {tokens}, 1)
             ON CONFLICT ("Day") DO UPDATE SET "Tokens" = "IngestionAiUsage"."Tokens" + EXCLUDED."Tokens", "Calls" = "IngestionAiUsage"."Calls" + 1
             """, cancellationToken);

    private DateOnly Today => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
}
