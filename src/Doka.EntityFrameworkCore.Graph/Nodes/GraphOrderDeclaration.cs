namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains explicit ordering before the compiler completes its unique native key suffix.</summary>
internal sealed record GraphOrderDeclaration(
    GraphPropertySelection Selection,
    bool Descending
);
