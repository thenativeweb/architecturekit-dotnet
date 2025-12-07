using Microsoft.EntityFrameworkCore;
using Pulse.Examples.RestMediatrEntityFramework.Application.Books.Projections;

namespace Pulse.Examples.RestMediatrEntityFramework.Infrastructure;

public class ExampleDbContext : DbContext
{
    public DbSet<Book> Books { get; set; }

    public ExampleDbContext(DbContextOptions<ExampleDbContext> options)
        : base(options)
    {
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        new BookTypeConfiguration().Configure(builder.Entity<Book>());
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<Subject>().HaveConversion<SubjectConverter>();
    }
}

