namespace Doka.Graph;

/// <summary>Marks incomplete or inconsistent measurement without changing the observed query's outcome.</summary>
[Flags]
internal enum GraphObservationInvalidity
{
    None = 0,
    ArithmeticOverflow = 1,
    RoleUnderflow = 2,
    InvalidIdentifier = 4,
    InvalidAmount = 8,
    CapacityUnderflow = 16,
    CounterMismatch = 32,
    IdentityMismatch = 64,
    CollectorReused = 128,
    InvalidArena = 256,
}
