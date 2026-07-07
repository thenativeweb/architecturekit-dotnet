using System;
using EventSourcingKit.Examples.RestMediatrPostgres.Domain.ReadModel.Projections.Catalog;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EventSourcingKit.Examples.RestMediatrPostgres.Infrastructure;

public class BookTypeConfiguration : IEntityTypeConfiguration<Book>
{
    public void Configure(EntityTypeBuilder<Book> builder)
    {
        builder.ToTable("books");

        builder.Property<Guid>(b => b.Id).HasColumnName("id").ValueGeneratedNever().IsRequired();
        builder.HasKey(b => b.Id);

        builder.OwnsOne(
            b => b.EventMetadata,
            b => b.ToJson("event_metadata")
        );

        builder.Property(b => b.Title).HasColumnName("title").IsRequired().HasMaxLength(200);
        builder.Property(b => b.Author).HasColumnName("author").IsRequired().HasMaxLength(100);
    }
}

