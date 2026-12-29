using Materia.Domain.Common;

namespace Materia.Domain.Inventory.Events;

/// <summary>
/// A spoken phrase the cashier confirmed as referring to this product. Learned from
/// corrections in the PoS voice-order flow so later matches hit exactly.
/// </summary>
public record ProductAliasLearned(
    ProductId ProductId,
    string Phrase,
    string LearnedBy,
    DateTime OccurredAt) : IDomainEvent;
