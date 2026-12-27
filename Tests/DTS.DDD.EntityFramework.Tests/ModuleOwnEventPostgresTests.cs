using System.Text.Json;
using DTS.DDD.Access;
using DTS.DDD.BaseTypes;
using DTS.DDD.EntityFramework.Inbox;
using DTS.DDD.EntityFramework.Integration;
using DTS.DDD.EntityFramework.Options;
using DTS.DDD.EntityFramework.Outbox;
using DTS.DDD.EntityFramework.Postgres;
using DTS.DDD.EntityFramework.Tests.Domain;
using DTS.DDD.EntityFramework.Tests.Domain.Events;
using DTS.DDD.EntityFramework.Tests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace DTS.DDD.EntityFramework.Tests;

/// <summary>
/// A module that handles its own integration event on Postgres. The outbox and the inbox share one context. The
/// handler saves as the scoped system role. That role holds no <c>UPDATE</c> privilege on the outbox table.
/// </summary>
public sealed class ModuleOwnEventPostgresTests(ExplicitCurrentUserPostgres postgres)
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_scoped_system_role_saves_the_handler_after_an_in_process_dispatch(bool requireExplicitCurrentUser)
    {
        var connectionString = await postgres.CreateDatabaseAsync(Cancellation);
        await CreateTablesAsync(connectionString);
        await using var provider = BuildHost(connectionString, requireExplicitCurrentUser);
        await QueueAsync(connectionString, provider);

        int processed;
        await using (var scope = provider.CreateAsyncScope())
        {
            processed = await scope.ServiceProvider.GetRequiredService<OutboxProcessor<OwnEventContext>>().ProcessPendingAsync(cancellationToken: Cancellation);
        }

        await using var owner = Owner(connectionString);
        var row = await owner.Outbox.AsNoTracking().SingleAsync(Cancellation);
        row.LastError.Should().BeNull("Postgres refuses a save of the scoped system role that writes the outbox row");
        processed.Should().Be(1);
        row.Attempts.Should().Be(1);
        row.ProcessedAt.Should().NotBeNull();
        (await owner.Receipts.AsNoTracking().SingleAsync(Cancellation)).Note.Should().Be($"Fiction by {ExplicitCurrentUserPostgres.SystemInRole}");
    }

    /// <summary>
    /// A host with <see cref="OutboxOptions.AlsoDispatchInProcess"/>. Without explicit callers, the in-process
    /// dispatch saves through the context. That save stores the incremented <c>Attempts</c>.
    /// </summary>
    private static ServiceProvider BuildHost(string connectionString, bool requireExplicitCurrentUser)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDDDToolkitEntityFramework(options =>
        {
            options.MapIntegrationEvents(contracts => contracts.Register<ShelfOpenedV3>());
            options.UseOutbox<OwnEventContext>(outbox =>
            {
                outbox.RegisterEvent<ShelfCreated>();
                outbox.PublishAs<ShelfCreated, ShelfOpenedV3>(created => new ShelfOpenedV3(created.ShelfId.ToString(), created.Name));
                outbox.SendInProcess();
                outbox.AlsoDispatchInProcess = true;
            });
            options.DispatchInProcess((provider, _, cancellationToken) => requireExplicitCurrentUser
                ? Task.CompletedTask
                : provider.GetRequiredService<OwnEventContext>().SaveChangesAsync(cancellationToken));
        });
        services.AddPostgresRowLevelSecurity();
        if (requireExplicitCurrentUser)
        {
            services.RequireExplicitCurrentUser();
        }

        services.AddDbContext<OwnEventContext>((provider, options) => options
            .UseNpgsql(connectionString)
            .UseDDDToolkit(provider)
            .UsePostgresRowLevelSecurity(provider));
        services.AddOutboxProcessor<OwnEventContext>();
        services.AddModuleIntegrationEvents<OwnEventContext>(module => module
            .Around((_, _, _) => TestAccess.BeginSystem("own-events"))
            .Handle<ShelfOpenedV3, OwnReceiptLog>());

        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    private static OwnEventContext Owner(string connectionString)
        => new(new DbContextOptionsBuilder<OwnEventContext>().UseNpgsql(connectionString).Options);

    private static async Task CreateTablesAsync(string connectionString)
    {
        await using var owner = Owner(connectionString);
        await owner.GetService<IRelationalDatabaseCreator>().CreateTablesAsync(Cancellation);

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Cancellation);
        await using var command = new NpgsqlCommand($"""
            GRANT USAGE ON SCHEMA own TO {ExplicitCurrentUserPostgres.SystemInRole};
            GRANT SELECT, INSERT ON own."InboxMessages", own."OwnReceipts" TO {ExplicitCurrentUserPostgres.SystemInRole};
            GRANT SELECT ON own."OutboxMessages" TO {ExplicitCurrentUserPostgres.SystemInRole};
            """, connection);
        await command.ExecuteNonQueryAsync(Cancellation);
    }

    private static async Task QueueAsync(string connectionString, IServiceProvider provider)
    {
        var outbox = provider.GetRequiredService<DDDEntityFrameworkOptions>().OutboxFor(typeof(OwnEventContext))!;
        var created = new ShelfCreated(ShelfId.CreateUnique(), "Fiction");

        await using var owner = Owner(connectionString);
        owner.Outbox.Add(new OutboxMessage
        {
            Id = created.EventId,
            EventName = "shelf.created",
            Version = 1,
            Payload = JsonSerializer.Serialize(created, outbox.JsonOptions),
            OccurredAt = created.OccurredAt,
            CreatedAt = DateTimeOffset.UtcNow,
            AggregateType = "Shelf",
            AggregateId = created.ShelfId.ToString(),
        });
        await owner.SaveChangesAsync(Cancellation);
    }

    /// <summary>The outbox, the inbox and a table of one module.</summary>
    private sealed class OwnEventContext(DbContextOptions<OwnEventContext> options) : DbContext(options)
    {
        public DbSet<OutboxMessage> Outbox => Set<OutboxMessage>();

        public DbSet<OwnReceipt> Receipts => Set<OwnReceipt>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.AddDomainEventOutbox(Database, schema: "own");
            modelBuilder.AddDomainEventInbox(Database, schema: "own");
            modelBuilder.Entity<OwnReceipt>().ToTable("OwnReceipts", "own");
        }
    }

    private sealed class OwnReceipt
    {
        public Guid Id { get; set; }

        public string Note { get; set; } = "";
    }

    /// <summary>Writes a receipt with the Postgres role of the save.</summary>
    [IntegrationEventConsumer("own-events.receipt-log")]
    private sealed class OwnReceiptLog(OwnEventContext context) : IIntegrationEventHandler<ShelfOpenedV3>
    {
        public async Task HandleAsync(ShelfOpenedV3 contract, IntegrationEventMessage message, CancellationToken cancellationToken)
        {
            var role = await context.Database.SqlQuery<string>($"""SELECT current_user::text AS "Value" """).SingleAsync(cancellationToken);
            context.Receipts.Add(new OwnReceipt { Id = Guid.CreateVersion7(), Note = $"{contract.DisplayName} by {role}" });
        }
    }
}
