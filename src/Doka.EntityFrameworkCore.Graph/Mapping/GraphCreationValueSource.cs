namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Describes where creation obtains each destination, including required runtime input.</summary>
internal enum GraphCreationValueSource { StructuralRole, FeatureRole, Data, HostDefault, Generated, Required }
