using System.Data.Common;
using DTS.DDD.Abstractions.Access;
using DTS.DDD.EntityFramework.Postgres;
using DTS.DDD.EntityFramework.Tests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using static DTS.DDD.EntityFramework.Tests.Infrastructure.SupabaseRowLevelSecurityDatabase;

namespace DTS.DDD.EntityFramework.Tests;

/// <summary>
/// A split query while another connection adds a list between its first and its second SQL query, against a real Postgres
/// with row level security.
/// </summary>
public sealed class SnapshotReadsTests(SupabaseRowLevelSecurityDatabase database) : IClassFixture<SupabaseRowLevelSecurityDatabase>, IAsyncLifetime
{
    // The added list comes before the stored one, so its line is the first row of the second SQL query.
    private static readonly Guid Added = Guid.Parse("00000000-0000-4000-8000-000000000001");
    private static readonly Guid Stored = Guid.Parse("00000000-0000-4000-8000-000000000002");
    private static readonly Guid OfBob = Guid.Parse("00000000-0000-4000-8000-000000000003");

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        if (!database.Available)
        {
            return;
        }

        await using (var connection = new NpgsqlConnection(database.OwnerConnectionString))
        {
            await connection.OpenAsync(Cancellation);
            await using var command = new NpgsqlCommand(
                PostgresRowAccess.SetupScript() + $"""

                GRANT USAGE ON SCHEMA ddd TO {LoginRole};
                GRANT EXECUTE ON PROCEDURE ddd.use_current_user(text, text, text[], text[]) TO {LoginRole};
                DROP TABLE IF EXISTS notes."Lines", notes."Lists";
                CREATE TABLE notes."Lists" ("Id" uuid PRIMARY KEY, "Owner" uuid NOT NULL);
                CREATE TABLE notes."Lines" ("Id" uuid PRIMARY KEY, "CheckListId" uuid NOT NULL REFERENCES notes."Lists" ("Id"));
                ALTER TABLE notes."Lists" ENABLE ROW LEVEL SECURITY;
                CREATE POLICY "A list is its owner's" ON notes."Lists" TO authenticated USING ("Owner" = (SELECT auth.uid()));
                GRANT SELECT ON notes."Lists", notes."Lines" TO authenticated;
                """,
                connection);
            await command.ExecuteNonQueryAsync(Cancellation);
        }

        await AddAsync(Stored, Alice);
        await AddAsync(OfBob, Bob);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

#if NET11_0_OR_GREATER
    [Fact]
    public async Task A_split_query_without_a_snapshot_fails_when_a_row_is_added_between_its_queries()
    {
        database.Require();
        await using var context = Context(RowLevelSecurityScope.Transaction);

        var read = () => Lists(context, Cancellation);

        await read.Should().ThrowAsync<DbQueryConcurrencyException>();
    }
#endif

    [Theory]
    [InlineData(RowLevelSecurityScope.Connection)]
    [InlineData(RowLevelSecurityScope.Transaction)]
    public async Task A_split_query_in_a_snapshot_reads_one_state_as_the_caller(RowLevelSecurityScope scope)
    {
        database.Require();
        await using var context = Context(scope);

        var first = await context.Database.InSnapshotAsync(token => Lists(context, token), Cancellation);
        var next = await context.Database.InSnapshotAsync(token => Lists(context, token), Cancellation);

        first.Should().ContainSingle("the other list was added after the snapshot, and Bob's list is hidden from Alice").Which.Id.Should().Be(Stored);
        first[0].Lines.Should().ContainSingle();
        next.Select(list => list.Id).Should().Equal([Added, Stored], "the next read has a snapshot of its own");
        next.Should().OnlyContain(list => list.Lines.Count == 1);
        context.Database.CurrentTransaction.Should().BeNull();
    }

    [Fact]
    public async Task A_read_in_a_transaction_of_the_context_uses_that_transaction()
    {
        database.Require();
        await using var context = Context(RowLevelSecurityScope.Transaction, adds: false);
        await using var transaction = await context.Database.BeginTransactionAsync(Cancellation);

        var used = await context.Database.InSnapshotAsync(_ => Task.FromResult(context.Database.CurrentTransaction), Cancellation);

        used.Should().BeSameAs(transaction);
        context.Database.CurrentTransaction.Should().BeSameAs(transaction, "the read did not end the transaction of its caller");
    }

    [Fact]
    public async Task A_failed_read_ends_its_transaction()
    {
        database.Require();
        await using var context = Context(RowLevelSecurityScope.Transaction, adds: false);

        var read = () => context.Database.InSnapshotAsync<int>(_ => throw new InvalidOperationException("the read failed"), Cancellation);

        await read.Should().ThrowAsync<InvalidOperationException>().WithMessage("the read failed");
        context.Database.CurrentTransaction.Should().BeNull();
        (await Lists(context, Cancellation)).Should().ContainSingle();
    }

    [Fact]
    public async Task A_read_works_on_another_database()
    {
        await using var connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(Cancellation);
        await using var context = new CheckListContext(new DbContextOptionsBuilder<CheckListContext>().UseSqlite(connection).Options);
        await context.Database.EnsureCreatedAsync(Cancellation);
        context.Add(new CheckList { Id = Stored, Owner = Alice, Lines = { new CheckLine { Id = Guid.NewGuid() } } });
        await context.SaveChangesAsync(Cancellation);

        var lists = await context.Database.InSnapshotAsync(token => Lists(context, token), Cancellation);

        lists.Should().ContainSingle().Which.Lines.Should().ContainSingle();
    }

    private static Task<List<CheckList>> Lists(CheckListContext context, CancellationToken cancellationToken)
        => context.Lists.AsNoTracking().Include(list => list.Lines).AsSplitQuery().OrderBy(list => list.Id).ToListAsync(cancellationToken);

    private CheckListContext Context(RowLevelSecurityScope scope, bool adds = true)
    {
        var alice = new UserOfTheTest { Current = CurrentUserSnapshot.FromClaims(ClaimsOf(Alice)) };
        var options = new DbContextOptionsBuilder<CheckListContext>()
            .UseNpgsql(database.ApplicationConnectionString)
            .AddInterceptors(new PostgresRowLevelSecurityInterceptor(alice, new PostgresRowLevelSecurityOptions { Scope = scope }));
        if (adds)
        {
            options.AddInterceptors(new AddsBeforeTheSecondQuery(() => AddAsync(Added, Alice)));
        }

        return new CheckListContext(options.Options);
    }

    private async Task AddAsync(Guid list, Guid owner)
    {
        await using var connection = new NpgsqlConnection(database.OwnerConnectionString);
        await connection.OpenAsync(Cancellation);
        await using var command = new NpgsqlCommand(
            """WITH list AS (INSERT INTO notes."Lists" VALUES ($1, $2) RETURNING "Id") INSERT INTO notes."Lines" SELECT gen_random_uuid(), "Id" FROM list""",
            connection)
        {
            Parameters = { new() { Value = list }, new() { Value = owner } },
        };
        await command.ExecuteNonQueryAsync(Cancellation);
    }

    private sealed class AddsBeforeTheSecondQuery(Func<Task> add) : DbCommandInterceptor
    {
        private int _queries;

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (++_queries == 2)
            {
                await add();
            }

            return result;
        }
    }

    private sealed class CheckListContext(DbContextOptions<CheckListContext> options) : DbContext(options)
    {
        public DbSet<CheckList> Lists => Set<CheckList>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.HasDefaultSchema("notes");
            modelBuilder.Entity<CheckLine>().ToTable("Lines");
        }
    }

    private sealed class CheckList
    {
        public Guid Id { get; set; }

        public Guid Owner { get; set; }

        public List<CheckLine> Lines { get; } = [];
    }

    private sealed class CheckLine
    {
        public Guid Id { get; set; }
    }
}
