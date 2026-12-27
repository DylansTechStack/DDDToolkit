using DTS.DDD.BaseTypes;
using DTS.DDD.EntityFramework.Outbox;
using DTS.DDD.EntityFramework.Tests.Domain;
using DTS.DDD.EntityFramework.Tests.Domain.Events;
using DTS.DDD.EntityFramework.Tests.Infrastructure;
using DTS.DDD.ExampleApi.Domain.UserAggregate.ValueObjects;
using DTS.DDD.ExampleLibrary.Common.ValueObjects;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace DTS.DDD.EntityFramework.Tests;

/// <summary>The service scope of a delivery of <see cref="OutboxBackgroundService{TContext}"/>.</summary>
public sealed class OutboxScopeTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"outbox-scope-{Guid.NewGuid():N}.db");

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        File.Delete(_file);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task A_drain_disposes_a_scoped_service_that_is_only_async_disposable(int maxDeliveries)
    {
        var disposed = 0;
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped(_ => new Renderer(() => Interlocked.Increment(ref disposed)));
        services.AddDDDToolkitEntityFramework(options => options
            .UseOutbox(outbox => outbox.RegisterEvent<ShelfCreated>().DeliverInParallel(maxDeliveries))
            .DispatchInProcess((provider, _, _) =>
            {
                _ = provider.GetRequiredService<Renderer>();
                return Task.CompletedTask;
            }));
        services.AddDbContext<LibraryContext>((provider, options) => options.UseSqlite($"DataSource={_file}").UseDDDToolkit(provider));
        services.AddOutboxBackgroundService<LibraryContext>(TimeSpan.FromHours(1));
        await using var host = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        await using (var scope = host.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<LibraryContext>();
            await context.Database.EnsureCreatedAsync(Cancellation);
            context.Shelves.Add(new Shelf(ShelfId.CreateUnique(), "north", UserId.CreateUnique(), CatId.CreateUnique(), null));
            await context.SaveChangesAsync(Cancellation);
        }

        await host.GetServices<IHostedService>().OfType<OutboxBackgroundService<LibraryContext>>().Single().DrainAsync(Cancellation);

        disposed.Should().Be(1);
    }

    private sealed class Renderer(Action onDisposed) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            onDisposed();
            return ValueTask.CompletedTask;
        }
    }
}
