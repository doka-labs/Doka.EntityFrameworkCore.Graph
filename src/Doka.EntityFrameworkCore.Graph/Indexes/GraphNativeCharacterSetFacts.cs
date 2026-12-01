namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Copies an explicitly qualified native character-set default without a provider annotation bag.</summary>
internal sealed record GraphNativeCharacterSetFacts(
    string AnnotationName,
    string Value
);
