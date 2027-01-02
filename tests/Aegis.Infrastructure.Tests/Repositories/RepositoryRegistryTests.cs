using Aegis.Infrastructure.Data;
using Aegis.Infrastructure.Repositories;
using Aegis.Shared.Repositories;
using FluentAssertions;
using System.Reflection;
using Franz.Common.EntityFramework.Configuration;
using Franz.Common.Mediator.Dispatchers;
using Franz.Common.MultiTenancy;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Aegis.Infrastructure.Tests.Repositories;

public sealed class RepositoryRegistryTests
{
    [Fact]
    public async Task RegisterOrUpdateAsync_is_idempotent_and_preserves_first_discovery()
    {
        await using var db = CreateContext();
        await db.Database.EnsureCreatedAsync();
        var sut = new RepositoryRegistry(db);
        var repository = CreateWorkingTree("/workspace/service");

        var first = await sut.RegisterOrUpdateAsync(repository);
        var second = await sut.RegisterOrUpdateAsync(repository with
        {
            GitDirectoryPath = "/workspace/service/.git",
            CommonGitDirectoryPath = "/workspace/service/.git"
        });

        second.Id.Should().Be(first.Id);
        second.IdentityPath.Should().Be(first.IdentityPath);
        second.FirstDiscoveredAt.Should().Be(first.FirstDiscoveredAt);
        second.LastDiscoveredAt.Should().BeOnOrAfter(first.LastDiscoveredAt);
        (await sut.GetAllAsync()).Should().ContainSingle();
    }

    [Fact]
    public async Task RegisterOrUpdateAsync_keeps_linked_worktrees_as_distinct_registrations()
    {
        await using var db = CreateContext();
        await db.Database.EnsureCreatedAsync();
        var sut = new RepositoryRegistry(db);

        var first = await sut.RegisterOrUpdateAsync(new DiscoveredRepository(
            "/workspace/main",
            "/workspace/main/.git/worktrees/main",
            "/workspace/main/.git",
            IsBare: false,
            IsLinkedWorktree: true));

        var second = await sut.RegisterOrUpdateAsync(new DiscoveredRepository(
            "/workspace/release",
            "/workspace/main/.git/worktrees/release",
            "/workspace/main/.git",
            IsBare: false,
            IsLinkedWorktree: true));

        first.Id.Should().NotBe(second.Id);
        first.CommonGitDirectoryPath.Should().Be(second.CommonGitDirectoryPath);
        (await sut.GetAllAsync()).Should().HaveCount(2);
    }

    [Fact]
    public async Task RegisterOrUpdateAsync_uses_git_directory_as_bare_repository_identity()
    {
        await using var db = CreateContext();
        await db.Database.EnsureCreatedAsync();
        var sut = new RepositoryRegistry(db);

        var registered = await sut.RegisterOrUpdateAsync(new DiscoveredRepository(
            WorkingTreePath: null,
            GitDirectoryPath: "/repositories/service.git",
            CommonGitDirectoryPath: "/repositories/service.git",
            IsBare: true,
            IsLinkedWorktree: false));

        registered.IdentityPath.Should().Be(Path.GetFullPath("/repositories/service.git"));
        registered.WorkingTreePath.Should().BeNull();
        registered.IsBare.Should().BeTrue();
    }

    [Fact]
    public async Task MarkStaleAsync_is_explicit_and_registration_reactivates_existing_identity()
    {
        await using var db = CreateContext();
        await db.Database.EnsureCreatedAsync();
        var sut = new RepositoryRegistry(db);
        var repository = CreateWorkingTree("/workspace/service");

        var registered = await sut.RegisterOrUpdateAsync(repository);
        (await sut.MarkStaleAsync(registered.Id)).Should().BeTrue();

        var stale = (await sut.GetAllAsync()).Should().ContainSingle().Which;
        stale.Status.Should().Be(RepositoryRegistryStatus.Stale);

        var rediscovered = await sut.RegisterOrUpdateAsync(repository);
        rediscovered.Id.Should().Be(registered.Id);
        rediscovered.Status.Should().Be(RepositoryRegistryStatus.Active);
        rediscovered.FirstDiscoveredAt.Should().Be(registered.FirstDiscoveredAt);
    }

    [Fact]
    public async Task MarkStaleAsync_returns_false_for_unknown_registration()
    {
        await using var db = CreateContext();
        await db.Database.EnsureCreatedAsync();
        var sut = new RepositoryRegistry(db);

        (await sut.MarkStaleAsync(999)).Should().BeFalse();
    }

    [Fact]
    public async Task RegisterOrUpdateAsync_rejects_non_bare_repository_without_working_tree()
    {
        await using var db = CreateContext();
        await db.Database.EnsureCreatedAsync();
        var sut = new RepositoryRegistry(db);
        var repository = new DiscoveredRepository(
            WorkingTreePath: null,
            GitDirectoryPath: "/workspace/service/.git",
            CommonGitDirectoryPath: "/workspace/service/.git",
            IsBare: false,
            IsLinkedWorktree: false);

        Func<Task> act = async () => await sut.RegisterOrUpdateAsync(repository);

        await act.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public void Repository_model_enforces_unique_identity_key()
    {
        using var db = CreateContext();

        var repositoryEntity = db.Model.FindEntityType(typeof(RepositoryEntity));
        repositoryEntity.Should().NotBeNull();
        repositoryEntity!.GetIndexes().Should().ContainSingle(index =>
            index.IsUnique &&
            index.Properties.Select(property => property.Name).SequenceEqual(new[] { "IdentityKey" }));
    }

    private static DiscoveredRepository CreateWorkingTree(string path) =>
        new(
            path,
            Path.Combine(path, ".git"),
            Path.Combine(path, ".git"),
            IsBare: false,
            IsLinkedWorktree: false);

    private static AegisDbContext CreateContext()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var options = new DbContextOptionsBuilder<AegisDbContext>()
            .UseSqlite(connection, contextOwnsConnection: true)
            .Options;

        return new AegisDbContext(
            options,
            DispatchProxy.Create<IDispatcher, NoOpDispatcherProxy>(),
            NullLogger<AegisDbContext>.Instance,
            Options.Create(new DatabaseOptions()),
            Options.Create(new MultiTenancyOptions()));
    }
}
