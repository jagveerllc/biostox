using Biostox.Domain.Intelligence;
using Biostox.Domain.Notes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Biostox.Infrastructure.Intelligence.Configurations;

public sealed class RecordCardConfiguration : IEntityTypeConfiguration<RecordCard>
{
    public void Configure(EntityTypeBuilder<RecordCard> b)
    {
        b.ToTable("RecordCards");
        b.HasKey(x => new { x.WorkspaceId, x.DevelopmentId });
        b.Property(x => x.DevelopmentId).HasMaxLength(Development.MaxIdLength);
        b.Property(x => x.Tags).HasColumnType("text[]").IsRequired();
        b.Ignore(x => x.IsEmpty);
        b.HasOne<Development>().WithMany().HasForeignKey(x => x.DevelopmentId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(x => x.Notes).WithOne().HasForeignKey(x => new { x.WorkspaceId, x.DevelopmentId }).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => new { x.WorkspaceId, x.UpdatedAt });
        b.HasIndex(x => x.AssigneeId);
    }
}

public sealed class RecordNoteConfiguration : IEntityTypeConfiguration<RecordNote>
{
    public void Configure(EntityTypeBuilder<RecordNote> b)
    {
        b.ToTable("RecordNotes");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.Text).HasMaxLength(RecordNote.MaxLength).IsRequired();
        b.HasIndex(x => x.AuthorId);
    }
}
