using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Pulse.Observing;

namespace Pulse.Examples.RestMediatrPostgres.Infrastructure;

public class CheckpointTypeConfiguration : IEntityTypeConfiguration<Checkpoint>
{
    public void Configure(EntityTypeBuilder<Checkpoint> builder)
    {
        builder.ToTable("checkpoints");

        builder.Property(c => c.EventId).HasColumnName("id").ValueGeneratedNever().IsRequired();
        builder.HasKey(c => c.EventId);
    }
}
