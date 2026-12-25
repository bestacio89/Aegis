using FluentAssertions;
using Franz.Common.EntityFramework.Configuration;
using Franz.Common.MultiTenancy;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Aegis.Infrastructure.Tests;

public sealed class DatabaseConfigurationTests
{
    [Fact]
    public void Runtime_configuration_binds_shared_postgres_database_without_tenant_isolation()
    {
        var values = new Dictionary<string, string?>
        {
            ["Database:Provider"] = "Postgres",
            ["Database:IsolationMode"] = "SharedDatabase",
            ["Database:ServerName"] = "127.0.0.1",
            ["Database:DatabaseName"] = "Aegis",
            ["Database:UserName"] = "postgres",
            ["Database:Password"] = "test-password",
            ["Database:Port"] = "5432",
            ["Database:SslMode"] = "Disable",
            ["Database:EnableSensitiveDataLogging"] = "false",
            ["MultiTenancy:Enabled"] = "false"
        };

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(values)
            .Build();

        var database = configuration.GetSection("Database").Get<DatabaseOptions>();
        var multiTenancy = configuration.GetSection("MultiTenancy").Get<MultiTenancyOptions>();

        database.Should().NotBeNull();
        database!.IsolationMode.Should().Be(DatabaseIsolationMode.SharedDatabase);
        database.ServerName.Should().Be("127.0.0.1");
        database.DatabaseName.Should().Be("Aegis");
        database.UserName.Should().Be("postgres");
        database.Password.Should().Be("test-password");
        database.Port.Should().Be(5432);
        database.SslMode.Should().Be("Disable");
        database.EnableSensitiveDataLogging.Should().BeFalse();
        multiTenancy.Should().NotBeNull();
        multiTenancy!.Enabled.Should().BeFalse();
    }
}
