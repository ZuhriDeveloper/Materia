using System.Text.Json;
using Materia.Application.Contracts.Inventory;
using Materia.Application.Contracts.Stores;
using Materia.Domain.Inventory;
using Materia.Domain.Inventory.Events;
using Materia.Infrastructure.Persistence;
using Materia.Infrastructure.Persistence.EventStore;
using Materia.Infrastructure.Persistence.Projections;
using Microsoft.EntityFrameworkCore;

namespace Materia.Infrastructure.Inventory;

public class ProductRepository(AppDbContext context, IProductSearchCache searchCache, ICurrentStore currentStore) : IProductRepository
{
    private const string AggregateType = "Product";

    public async Task<Product?> GetByIdAsync(ProductId id, CancellationToken ct = default)
    {
        var storeId = currentStore.StoreId;
        var stored = await context.StoredEvents
            .Where(e => e.AggregateId == id.Value && e.AggregateType == AggregateType && e.StoreId == storeId)
            .OrderBy(e => e.Version)
            .ToListAsync(ct);

        if (stored.Count == 0) return null;

        var events = stored.Select(e => EventSerializer.Deserialize(e.EventType, e.EventData));
        return Product.Reconstitute(events);
    }

    public async Task SaveAsync(Product product, CancellationToken ct = default)
    {
        var newEvents = product.DomainEvents;
        if (newEvents.Count == 0) return;

        var baseVersion = product.Version - newEvents.Count;
        var storeId = currentStore.StoreId;

        for (var i = 0; i < newEvents.Count; i++)
        {
            var evt = newEvents[i];
            context.StoredEvents.Add(new StoredEvent
            {
                StoreId = storeId,
                AggregateType = AggregateType,
                AggregateId = product.Id.Value,
                Version = baseVersion + i + 1,
                EventType = EventTypeRegistry.GetName(evt),
                EventData = EventSerializer.Serialize(evt),
                OccurredAt = evt.OccurredAt,
            });
        }

        await UpdateProjectionAsync(product, newEvents, ct);
        await context.SaveChangesAsync(ct);
        product.ClearDomainEvents();

        // Product catalog changed — drop the cached autocomplete catalog.
        await searchCache.InvalidateAsync(ct);
    }

    private async Task UpdateProjectionAsync(
        Product product,
        IReadOnlyList<Domain.Common.IDomainEvent> newEvents,
        CancellationToken ct)
    {
        var projection = await context.ProductReadModels.FindAsync([product.Id.Value], ct);

        if (projection is null)
        {
            var created = newEvents.OfType<ProductCreated>().FirstOrDefault();
            projection = new ProductReadModel
            {
                Id = product.Id.Value,
                StoreId = currentStore.StoreId,
                BaseUnit = product.BaseUnit.Value,
                CreatedBy = created?.CreatedBy ?? string.Empty,
                CreatedAt = created?.OccurredAt ?? DateTime.UtcNow,
            };
            context.ProductReadModels.Add(projection);
        }

        // Always reflect latest aggregate state
        projection.Name = product.Name;
        projection.Description = product.Description;
        projection.BaseUnit = product.BaseUnit.Value;
        projection.SalePrice = product.SalePrice;
        projection.Barcode = product.Barcode;
        projection.IsActive = product.IsActive;
        projection.UnitConversionsJson = JsonSerializer.Serialize(
            product.UnitConversions.Select(c => new { c.FromUnit.Value, toUnit = c.ToUnit.Value, c.Factor, salePrice = c.SalePrice }));
        projection.CategoryIdsJson = JsonSerializer.Serialize(
            product.CategoryIds.Select(id => id.Value));
        projection.AliasesJson = JsonSerializer.Serialize(product.Aliases);

        await SyncColorVariantsAsync(product, ct);

        if (newEvents.Any(e => e is not ProductCreated))
        {
            projection.UpdatedBy = newEvents.Last() switch
            {
                ProductNameUpdated e => e.UpdatedBy,
                ProductDescriptionUpdated e => e.UpdatedBy,
                ProductSalePriceChanged e => e.ChangedBy,
                ProductBarcodeChanged e => e.ChangedBy,
                ProductDeactivated e => e.DeactivatedBy,
                ProductActivated e => e.ActivatedBy,
                ProductAliasLearned e => e.LearnedBy,
                ProductCategoryAssigned e => e.UpdatedBy,
                ProductCategoryRemoved e => e.UpdatedBy,
                ProductUnitConversionAdded e => e.UpdatedBy,
                ProductUnitConversionRemoved e => e.UpdatedBy,
                ProductColorVariantAdded e => e.UpdatedBy,
                ProductColorVariantUpdated e => e.UpdatedBy,
                ProductColorVariantRemoved e => e.UpdatedBy,
                ProductColorVariantDeactivated e => e.UpdatedBy,
                ProductColorVariantActivated e => e.UpdatedBy,
                ProductBaseUnitChanged e => e.ChangedBy,
                _ => projection.UpdatedBy,
            };
            projection.UpdatedAt = newEvents.Last().OccurredAt;
        }
    }

    /// <summary>
    /// Reconciles the dedicated variant read-model rows with the aggregate's current
    /// variant set: inserts new variants, updates changed ones, deletes removed ones.
    /// </summary>
    private async Task SyncColorVariantsAsync(Product product, CancellationToken ct)
    {
        var existing = await context.ProductVariantReadModels
            .Where(v => v.ProductId == product.Id.Value)
            .ToListAsync(ct);

        var currentIds = product.ColorVariants.Select(v => v.Id.Value).ToHashSet();

        foreach (var row in existing.Where(r => !currentIds.Contains(r.Id)))
            context.ProductVariantReadModels.Remove(row);

        var existingById = existing.ToDictionary(r => r.Id);
        foreach (var variant in product.ColorVariants)
        {
            if (!existingById.TryGetValue(variant.Id.Value, out var row))
            {
                row = new ProductVariantReadModel { Id = variant.Id.Value, StoreId = currentStore.StoreId, ProductId = product.Id.Value };
                context.ProductVariantReadModels.Add(row);
            }

            row.ColorName = variant.Color.Name;
            row.ColorCode = variant.Color.Code;
            row.Barcode = variant.Barcode;
            row.PriceOverride = variant.PriceOverride;
            row.IsActive = variant.IsActive;
        }
    }
}
