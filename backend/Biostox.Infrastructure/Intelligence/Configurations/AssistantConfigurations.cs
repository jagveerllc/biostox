using System.Text.Json;
using Biostox.Domain.Assistant;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Biostox.Infrastructure.Intelligence.Configurations;

/// <summary>A person's assistant conversations in a workspace.</summary>
public sealed class AssistantThreadConfiguration : IEntityTypeConfiguration<AssistantThread>
{
    public void Configure(EntityTypeBuilder<AssistantThread> b)
    {
        b.ToTable("AssistantThreads");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.Title).HasMaxLength(AssistantThread.MaxTitleLength).IsRequired();
        // The person's threads, most recent first; pruning.
        b.HasIndex(x => new { x.WorkspaceId, x.UserId, x.UpdatedAt });
        b.HasIndex(x => x.UpdatedAt);
    }
}

/// <summary>One question and its answer; deleted with its thread.</summary>
public sealed class AssistantRunConfiguration : IEntityTypeConfiguration<AssistantRun>
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public void Configure(EntityTypeBuilder<AssistantRun> b)
    {
        b.ToTable("AssistantRuns");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.HasOne<AssistantThread>().WithMany().HasForeignKey(x => x.ThreadId).OnDelete(DeleteBehavior.Cascade);
        b.Property(x => x.Question).HasMaxLength(AssistantRun.MaxQuestionLength).IsRequired();
        b.Property(x => x.Context).HasColumnType("jsonb").IsRequired()
            .HasConversion(
                value => JsonSerializer.Serialize(value, JsonOptions),
                json => JsonSerializer.Deserialize<AssistantContext>(json, JsonOptions) ?? new AssistantContext(null, null),
                new ValueComparer<AssistantContext>(
                    (a, c) => JsonSerializer.Serialize(a, JsonOptions) == JsonSerializer.Serialize(c, JsonOptions),
                    value => JsonSerializer.Serialize(value, JsonOptions).GetHashCode(),
                    value => value));
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Answer).HasMaxLength(AssistantRun.MaxAnswerLength);
        Json(b.Property(x => x.Citations));
        Json(b.Property(x => x.StepLog));
        b.Property(x => x.ModelProvider).HasMaxLength(AssistantRun.MaxProviderLength);
        b.Property(x => x.ModelName).HasMaxLength(AssistantRun.MaxModelLength);
        b.Property(x => x.Error).HasMaxLength(AssistantRun.MaxErrorLength);
        b.Ignore(x => x.IsFinished);
        // A cancel and the run finishing at the same moment can't both win.
        b.Property<uint>("Version").IsRowVersion();

        // A thread's turns; the hourly limit and one-at-a-time per person; the daily cap per workspace; clean-up.
        b.HasIndex(x => new { x.ThreadId, x.CreatedAt });
        b.HasIndex(x => new { x.UserId, x.CreatedAt });
        b.HasIndex(x => new { x.WorkspaceId, x.CreatedAt });
        b.HasIndex(x => new { x.Status, x.CreatedAt });
    }

    /// <summary>A list stored as <c>jsonb</c> (never null: an empty list is <c>[]</c>).</summary>
    private static void Json<T>(PropertyBuilder<IReadOnlyList<T>> property) =>
        property.HasColumnType("jsonb").IsRequired()
            .HasConversion(
                list => JsonSerializer.Serialize(list, JsonOptions),
                json => JsonSerializer.Deserialize<List<T>>(json, JsonOptions) ?? new List<T>(),
                new ValueComparer<IReadOnlyList<T>>(
                    (a, c) => JsonSerializer.Serialize(a, JsonOptions) == JsonSerializer.Serialize(c, JsonOptions),
                    list => JsonSerializer.Serialize(list, JsonOptions).GetHashCode(),
                    list => list.ToList()));
}
