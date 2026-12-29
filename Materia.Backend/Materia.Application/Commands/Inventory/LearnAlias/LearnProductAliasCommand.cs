namespace Materia.Application.Commands.Inventory.LearnAlias;

/// <param name="Phrase">The spoken phrase the cashier confirmed refers to this product.</param>
public record LearnProductAliasCommand(Guid ProductId, string Phrase, string LearnedBy);
