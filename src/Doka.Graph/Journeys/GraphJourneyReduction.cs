namespace Doka.Graph;

/// <summary>Names only the independently compared private reductions of the one journey engine.</summary>
[Flags]
internal enum GraphJourneyReduction
{
    /// <summary>Retain the exact-state reference without the compared reductions.</summary>
    None = 0,

    /// <summary>Use same-arrival Pareto simulation.</summary>
    R1 = 1,

    /// <summary>Use qualified same-window earlier-arrival imitation.</summary>
    R2 = 2,

    /// <summary>Collapse proved equivalent complete arrival plateaus.</summary>
    R3 = 4,

    /// <summary>Use whole-relation certified schedule translation.</summary>
    R4 = 8,

    /// <summary>Skip proved impossible immediate-continuation prefixes of no-wait departure families.</summary>
    R5 = 16,

    /// <summary>Bound earliest-arrival agenda keys by proved incoming target availability.</summary>
    R6 = 32,

    /// <summary>Certify a fastest witness at the latest start across delay-preserving alternatives.</summary>
    R7 = 64,

    /// <summary>Enable each rule only where its complete qualification holds.</summary>
    All = R1 | R2 | R3 | R4 | R5 | R6 | R7,
}
