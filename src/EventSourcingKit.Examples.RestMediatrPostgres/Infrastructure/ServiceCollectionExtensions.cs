using System;
using EventSourcingKit.Utils.TestContainers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace EventSourcingKit.Examples.RestMediatrPostgres.Infrastructure;

public static class ServiceCollectionExtensions
{
    public static void AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration,
        Action<PostgreSqlConnectionOptions>? configureOptions = null
    )
    {
        var options =
            configuration.GetSection("PostgreSql").Get<PostgreSqlConnectionOptions>()
            ?? throw new InvalidOperationException("PostgreSql configuration section is missing.");

        configureOptions?.Invoke(options);

        var uri = new Uri(options.Url);
        var userInfo = uri.UserInfo.Split(':');

        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.Port,
            Username = userInfo[0],
            Password = userInfo[1],
            Database = options.Database,
            IncludeErrorDetail = true
        };

        var dataSourceBuilder = new NpgsqlDataSourceBuilder(builder.ToString());

        services.AddDbContext<PostgreSqlDbContext>(opts =>
            {
                opts.UseNpgsql(dataSourceBuilder.Build());
                opts.EnableSensitiveDataLogging();
                opts.EnableDetailedErrors();
            }
        );
    }
}
