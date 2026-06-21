using EventSourcingKit.Observing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EventSourcingKit.Examples.RestMediatrPostgres.Infrastructure;

public class CheckpointTypeConfiguration : IEntityTypeConfiguration<Checkpoint>
{
    public void Configure(EntityTypeBuilder<Checkpoint> builder)
    {
        builder.ToTable("checkpoints");

        builder.Property(c => c.EventId).HasColumnName<uint?>("id").ValueGeneratedNever().IsRequired();
        builder.HasKey(c => c.EventId);
    }
}
