using Biostox.Domain.Users;
using Biostox.Domain.Workspaces;
using Jagveer.Platform.Runtime.Accounts;
using Jagveer.Platform.Runtime.Channels;
using Microsoft.EntityFrameworkCore;

namespace Biostox.Infrastructure.Workspaces;

/// <summary>
/// Who may open what: the people who signed in and their workspaces, and what the shared packages keep (API keys, deleted
/// people, how far the lists of Accounts are read, charges to send). And where a workspace's briefings are posted.
/// </summary>
public sealed class WorkspacesDbContext(DbContextOptions<WorkspacesDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Workspace> Workspaces => Set<Workspace>();
    public DbSet<WorkspaceMember> WorkspaceMembers => Set<WorkspaceMember>();
    public DbSet<Briefing> Briefings => Set<Briefing>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.AddAccountTables();
        modelBuilder.AddChannelTables();

        modelBuilder.Entity<User>(builder =>
        {
            builder.ToTable("Users");
            builder.HasKey(x => x.Id);
            builder.Property(x => x.Id).ValueGeneratedNever();
            builder.Property(x => x.Sub).HasMaxLength(User.MaxSubLength).IsRequired();
            builder.Property(x => x.Name).HasMaxLength(User.MaxNameLength);
            builder.HasIndex(x => x.Sub).IsUnique();
        });

        modelBuilder.Entity<Workspace>(builder =>
        {
            builder.ToTable("Workspaces");
            builder.HasKey(x => x.Id);
            builder.Property(x => x.Id).ValueGeneratedNever();
            builder.Property(x => x.ExternalId).HasMaxLength(Workspace.MaxExternalIdLength).IsRequired();
            builder.Property(x => x.Slug).HasMaxLength(Workspace.MaxSlugLength).IsRequired();
            builder.Property(x => x.Name).HasMaxLength(Workspace.MaxNameLength).IsRequired();
            builder.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20).IsRequired();
            builder.HasIndex(x => x.ExternalId).IsUnique();
        });

        modelBuilder.Entity<WorkspaceMember>(builder =>
        {
            builder.ToTable("WorkspaceMembers");
            builder.HasKey(x => new { x.WorkspaceId, x.UserId });
            builder.Property(x => x.Role).HasConversion<string>().HasMaxLength(20).IsRequired();
            builder.HasIndex(x => x.UserId);
        });

        modelBuilder.Entity<Briefing>(builder =>
        {
            builder.ToTable("Briefings");
            builder.HasKey(x => x.WorkspaceId);
            builder.Property(x => x.WorkspaceId).ValueGeneratedNever();
            // Two workers can't both post a day's, and a comment written meanwhile isn't lost.
            builder.Property(x => x.DoneOn).IsConcurrencyToken();
            builder.Property(x => x.Comment).HasMaxLength(Briefing.MaxCommentLength).IsConcurrencyToken();
        });
    }
}
