using AwesomeAssertions;
using Kennels.Api;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Matchmark.Sample.Tests;

/// <summary>
/// The generated EF Core helper for references (docs/reference/traits/references.md), on a database: each onDelete the spec
/// declares is what a delete does, run as SQL so that it's the foreign key that answers and not EF's change tracker.
/// </summary>
public sealed class EntityReferenceTests : IDisposable
{
    private static readonly Dictionary<string, string> WalkMap = new() { ["dog"] = "DogId" };

    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly KennelsDb _db;

    public EntityReferenceTests()
    {
        _connection.Open();
        _db = new KennelsDb(new DbContextOptionsBuilder<KennelsDb>().UseSqlite(_connection).Options);
        _ = _db.Database.EnsureCreated();
        _ = _db.Add(new OwnerRecord { Id = 1 });
        _ = _db.Add(new OwnerRecord { Id = 2 });
        _ = _db.Add(new VetRecord { Id = 1 });
        _ = _db.SaveChanges();
        _ = _db.Add(new DogRecord { Id = 1, OwnerId = 1, VetId = 1 });
        _ = _db.SaveChanges();
        _ = _db.Add(new WalkRecord { Id = 1, DogId = 1, BookedBy = 2 });
        _ = _db.SaveChanges();
        _db.ChangeTracker.Clear();
    }

    [Fact]
    public async Task A_restricted_delete_is_refused_while_something_refers_to_it()
    {
        var delete = () => _db.Set<OwnerRecord>().Where(o => o.Id == 1).ExecuteDeleteAsync(TestContext.Current.CancellationToken);
        (await delete.Should().ThrowAsync<SqliteException>()).Which.Message.Should().Contain("FOREIGN KEY constraint failed");

        _ = await _db.Set<DogRecord>().ExecuteDeleteAsync(TestContext.Current.CancellationToken);
        (await delete()).Should().Be(1, "nothing refers to it now");
    }

    [Fact]
    public async Task A_cascading_delete_deletes_what_refers_to_it()
    {
        (await _db.Set<DogRecord>().Where(d => d.Id == 1).ExecuteDeleteAsync(TestContext.Current.CancellationToken)).Should().Be(1);
        (await _db.Set<WalkRecord>().CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
    }

    [Fact]
    public async Task A_clearing_delete_leaves_what_refers_to_it_with_null()
    {
        (await _db.Set<VetRecord>().Where(v => v.Id == 1).ExecuteDeleteAsync(TestContext.Current.CancellationToken)).Should().Be(1);
        (await _db.Set<DogRecord>().SingleAsync(TestContext.Current.CancellationToken)).VetId.Should().BeNull();
    }

    [Fact]
    public async Task A_reference_declared_none_may_dangle()
    {
        (await _db.Set<OwnerRecord>().Where(o => o.Id == 2).ExecuteDeleteAsync(TestContext.Current.CancellationToken)).Should().Be(1);
        (await _db.Set<WalkRecord>().SingleAsync(TestContext.Current.CancellationToken)).BookedBy.Should().Be(2);
    }

    [Fact]
    public void A_navigation_the_entity_has_is_kept_and_no_second_relationship_is_made()
    {
        var dog = _db.Model.FindEntityType(typeof(DogRecord))!;
        var owner = dog.FindNavigation(nameof(DogRecord.Owner))!.ForeignKey;
        owner.Properties.Select(p => p.Name).Should().Equal("OwnerId");
        owner.DeleteBehavior.Should().Be(DeleteBehavior.Restrict, "by convention a required one cascades; the spec says restrict");
        dog.GetForeignKeys().Should().HaveCount(2, "the owner's and the vet's");
        dog.GetProperties().Select(p => p.Name).Should().BeEquivalentTo("Id", "OwnerId", "VetId");
    }

    [Fact]
    public void A_reference_the_spec_doesn_t_declare_is_refused()
    {
        var apply = () => new ModelBuilder().ApplyKennelsReferences<DogRecord, OwnerRecord>("Dog", "/owner/{ownerId}");
        apply.Should().Throw<ArgumentException>().WithMessage("*no reference from 'Dog' to '/owner/{ownerId}'*Dog.ownerId to /owners/{ownerId}*");
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }

    private sealed class OwnerRecord
    {
        public int Id { get; set; }
    }

    private sealed class VetRecord
    {
        public int Id { get; set; }
    }

    private sealed class DogRecord
    {
        public int Id { get; set; }

        public int OwnerId { get; set; }

        /// <summary>A navigation, which EF finds by convention with a cascade of its own.</summary>
        public OwnerRecord? Owner { get; set; }

        /// <summary>No navigation: the helper makes the relationship.</summary>
        public int? VetId { get; set; }
    }

    private sealed class WalkRecord
    {
        public int Id { get; set; }

        public int DogId { get; set; }

        public int BookedBy { get; set; }
    }

    private sealed class KennelsDb(DbContextOptions<KennelsDb> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
            => _ = modelBuilder
                .ApplyKennelsReferences<DogRecord, OwnerRecord>("Dog", "/owners/{ownerId}")
                .ApplyKennelsReferences<DogRecord, VetRecord>("Dog", "/vets/{vetId}")
                .ApplyKennelsReferences<WalkRecord, DogRecord>("Walk", "/dogs/{dogId}", WalkMap)
                .ApplyKennelsReferences<WalkRecord, OwnerRecord>("Walk", "/owners/{ownerId}");
    }
}
