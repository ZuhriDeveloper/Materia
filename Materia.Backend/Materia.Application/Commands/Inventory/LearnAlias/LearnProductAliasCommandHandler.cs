using Materia.Application.Contracts.Inventory;
using Materia.Domain.Common;
using Materia.Domain.Inventory;

namespace Materia.Application.Commands.Inventory.LearnAlias;

/// <summary>
/// Records what the cashier actually said for a product they picked by hand, so the voice-order
/// matcher resolves that phrase exactly next time. This is how accuracy improves over time
/// without anyone maintaining a synonym list.
/// </summary>
public class LearnProductAliasCommandHandler(IProductRepository productRepository)
{
    public async Task HandleAsync(LearnProductAliasCommand command, CancellationToken ct = default)
    {
        var product = await productRepository.GetByIdAsync(ProductId.From(command.ProductId), ct)
            ?? throw new DomainException($"Product '{command.ProductId}' not found.");

        product.LearnAlias(command.Phrase, command.LearnedBy);

        // SaveAsync is a no-op when the alias was already known, so repeated confirmations
        // of the same phrase cost nothing.
        await productRepository.SaveAsync(product, ct);
    }
}
