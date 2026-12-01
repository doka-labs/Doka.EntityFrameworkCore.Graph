namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Identifies why an actual generated or propagated slot is indispensable to a selected proof save.</summary>
[Flags]
internal enum GraphHostProofAddressRole : byte
{
    None = 0,
    Graph = 1,
    Canonical = 2,
    Logical = 4,
    Physical = 8,
    ForeignKey = 16,
    Proof = 32,
    Applicability = 64,
}
