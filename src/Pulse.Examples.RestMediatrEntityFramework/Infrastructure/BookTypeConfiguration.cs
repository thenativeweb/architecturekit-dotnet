using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Pulse.Examples.RestMediatrEntityFramework.Application.Projections;

namespace Pulse.Examples.RestMediatrEntityFramework.Infrastructure;

public class BookTypeConfiguration : IEntityTypeConfiguration<Book>
{
  public void Configure(EntityTypeBuilder<Book> builder)
  {
    builder.ToTable("books");

    builder.Property(b => b.Id).HasColumnName("id").ValueGeneratedNever().IsRequired();
    builder.HasKey(b => b.Id);

    // builder.Property(b => b.EventMetadata).HasColumnType("jsonb");
    builder.Ignore(b => b.EventMetadata);
    // builder.OwnsOne(
    //   b => b.EventMetadata,
    //   b => b.ToJson()
    // );

    builder.Property(b => b.Title).HasColumnName("title").IsRequired().HasMaxLength(200);
    builder.Property(b => b.Author).HasColumnName("author").IsRequired().HasMaxLength(100);
  }
}
