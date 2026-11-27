// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using VitalStream.Core.Data;

namespace VitalStream.Core.Tests;

/// <summary>Checks that need no database server.</summary>
public sealed class ModelTests
{
    private const string UnusedServer = "Host=unused.invalid;Database=unused";

    [Fact]
    public void EveryEntity_HasAQueryFilterAndAnOwner()
    {
        using var context = CreateContext(UnusedServer);

        Assert.All(context.Model.GetEntityTypes(), entityType =>
        {
            Assert.NotEmpty(entityType.GetDeclaredQueryFilters());
            Assert.NotNull(entityType.FindAnnotation(OwnershipModel.OwnerAnnotation));
        });
    }

    [Fact]
    public void ContinuousIntegration_DoesNotSkipThePostgresTests()
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true")
        {
            Assert.Null(PostgresTestDatabase.SkipReason);
        }
    }

    [Fact]
    public void Migrations_MatchTheModel()
    {
        using var context = CreateContext(UnusedServer);

        Assert.False(context.Database.HasPendingModelChanges());
    }

    [Fact]
    public void ErrorDetails_AreForcedOff()
    {
        using var context = CreateContext(UnusedServer + ";Include Error Detail=true");

        var effective = new NpgsqlConnectionStringBuilder(context.Database.GetConnectionString());

        Assert.False(effective.IncludeErrorDetail);
    }

    [Fact]
    public void TransientErrors_AreRetried()
    {
        using var context = CreateContext(UnusedServer);

        Assert.True(context.Database.CreateExecutionStrategy().RetriesOnFailure);
    }

    [Fact]
    public void Registration_WithoutAConnectionString_Fails()
    {
        var configuration = new ConfigurationBuilder().Build();

        var error = Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddVitalStreamData(configuration));

        Assert.Contains("ConnectionStrings__VitalStream", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Registration_BindsEachScopesContextToItsUser()
    {
        var userId = Guid.NewGuid();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection([new("ConnectionStrings:VitalStream", UnusedServer)])
            .Build();
        var services = new ServiceCollection();
        services.AddScoped<ICurrentUser>(_ => new TestCurrentUser(userId));
        services.AddVitalStreamData(configuration);
        await using var provider = services.BuildServiceProvider(validateScopes: true);
        await using var scope = provider.CreateAsyncScope();

        var factory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<VitalStreamDbContext>>();
        await using var context = await factory.CreateDbContextAsync();

        Assert.Equal(userId, context.CurrentUserId);
    }

    [Fact]
    public void Registration_WithoutAuthentication_IsAnonymous()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection([new("ConnectionStrings:VitalStream", UnusedServer)])
            .Build();
        using var provider = new ServiceCollection().AddVitalStreamData(configuration).BuildServiceProvider();
        using var scope = provider.CreateScope();

        Assert.Null(scope.ServiceProvider.GetRequiredService<VitalStreamDbContext>().CurrentUserId);
    }

    private static VitalStreamDbContext CreateContext(string connectionString)
    {
        var options = new DbContextOptionsBuilder<VitalStreamDbContext>();
        options.UseVitalStreamPostgres(connectionString);
        return new VitalStreamDbContext(options.Options, new AnonymousUser());
    }
}
