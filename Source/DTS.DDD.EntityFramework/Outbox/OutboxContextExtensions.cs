using DTS.DDD.EntityFramework.Interceptors;
using DTS.DDD.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace DTS.DDD.EntityFramework.Outbox;

/// <summary>Adds a domain event to the outbox of a context without an aggregate.</summary>
public static class OutboxContextExtensions
{
    /// <summary>
    /// Adds the outbox row of <paramref name="domainEvent"/> to <paramref name="context"/>. The next <c>SaveChanges</c> stores the row, and the outbox
    /// delivers the event in the same way as an event of an aggregate. <see cref="OutboxMessage.AggregateType"/> and
    /// <see cref="OutboxMessage.AggregateId"/> stay null.
    /// <para>
    /// An event that describes a change of an aggregate belongs in <c>RaiseDomainEvent</c> of that aggregate. Call <c>AddToOutbox</c> in a
    /// handler that publishes an event without changing an aggregate, for example for an order that the handler refused.
    /// </para>
    /// </summary>
    /// <param name="context">The context that saves the row. Its options come from <c>UseDDDToolkit</c>, and it has an outbox.</param>
    /// <param name="domainEvent">The event.</param>
    /// <exception cref="InvalidOperationException">The context was built without <c>UseDDDToolkit</c>, or it has no outbox.</exception>
    public static void AddToOutbox(this DbContext context, IDomainEvent domainEvent)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(domainEvent);

        var interceptor = context.GetService<IDbContextOptions>().FindExtension<CoreOptionsExtension>()?.Interceptors?
            .OfType<PublishDomainEventsInterceptor>().FirstOrDefault()
            ?? throw new InvalidOperationException(
                $"'{context.GetType().Name}' was built without the DDDToolkit interceptors, so it has no outbox. " +
                "Configure it with options.UseDDDToolkit(serviceProvider).");
        interceptor.AddToOutbox(context, domainEvent);
    }
}
