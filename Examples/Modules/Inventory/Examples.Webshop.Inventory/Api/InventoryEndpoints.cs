using DTS.DDD.EntityFramework;
using DTS.DDD.Exceptions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Examples.Webshop.Inventory.Api;

/// <summary>Inventory's HTTP surface: what is in stock, and goods arriving.</summary>
public static class InventoryEndpoints
{
    public static IEndpointRouteBuilder MapInventoryEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/stock", async (InventoryContext inventory, CancellationToken cancellationToken) =>
            (await inventory.StockItems.OrderBy(item => item.Sku).ToListAsync(cancellationToken))
                .Select(item => new { item.Sku, item.OnHand, item.Reserved, item.Available }));

        app.MapGet("/stock/overview", async (InventoryContext inventory, CancellationToken cancellationToken) =>
        {
            // The two queries run in one snapshot, so Reserved of an item equals the sum of the quantities of its reserved lines.
            var (items, reservations) = await inventory.Database.InSnapshotAsync(
                async token => (
                    await inventory.StockItems.AsNoTracking().OrderBy(item => item.Sku).ToListAsync(token),
                    await inventory.StockReservations.AsNoTracking().Where(r => r.Status == ReservationStatus.Reserved).ToListAsync(token)),
                cancellationToken);
            var lines = reservations.SelectMany(r => r.Lines, (r, line) => new { order = r.Order.ToString(), line.Sku, line.Quantity }).ToLookup(line => line.Sku);

            return items.Select(item => new { item.Sku, item.OnHand, item.Reserved, orders = lines[item.Sku].Select(line => new { line.order, line.Quantity }) });
        });

        app.MapGet("/reservations", async (InventoryContext inventory, CancellationToken cancellationToken) =>
            (await inventory.StockReservations.ToListAsync(cancellationToken))
                .Select(r => new { id = r.Id.ToString(), order = r.Order.ToString(), status = r.Status.ToString(), r.Refusal }));

        app.MapPost("/stock/{sku}/receive", async (string sku, Receive body, InventoryContext inventory, CancellationToken cancellationToken) =>
        {
            if (body.Quantity < 1)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["quantity"] = ["Receive at least one."] });
            }

            var item = await inventory.StockItems.SingleOrDefaultAsync(i => i.Sku == sku, cancellationToken);
            if (item is null)
            {
                inventory.StockItems.Add(item = new StockItem(StockItemId.Create(), sku, body.Quantity));
            }
            else
            {
                item.Receive(body.Quantity);
            }

            try
            {
                await inventory.SaveChangesAsync(cancellationToken);
            }
            catch (ConcurrencyConflictException conflict)
            {
                return Results.Conflict(conflict.Message);
            }

            return Results.Ok(new { item.Sku, item.OnHand, item.Reserved, item.Available });
        });

        return app;
    }

    public sealed record Receive(int Quantity);
}
