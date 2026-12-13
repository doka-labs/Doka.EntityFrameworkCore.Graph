namespace Doka.EntityFrameworkCore.Graph.Migrations.Tests;

/// <summary>Names the host schema before, during, and after an optional graph mapping's lifetime.</summary>
public enum GraphMigrationStage
{
    /// <summary>The populated host schema before Graph owns any additional schema.</summary>
    Baseline,

    /// <summary>The same host schema with graph indexes and optional private storage.</summary>
    Current,

    /// <summary>The preserved host schema after the graph mapping is removed.</summary>
    Retired,

    /// <summary>The host explicitly owns complete parent keys before enabling Graph constraints.</summary>
    PreparedParents,

    /// <summary>Graph reuses previously migrated host-owned complete parent keys.</summary>
    CurrentOnPreparedParents,

    /// <summary>The graph mapping is retired while complete parent keys remain host-owned.</summary>
    RetiredToPreparedParents,

    /// <summary>Graph uses prepared host keys, private proofs and worksets without optional cyclic adjacency.</summary>
    CurrentWithoutAdjacencyOnPreparedParents,

    /// <summary>A directed host with composite keys and no change journal.</summary>
    JournalHost,

    /// <summary>Requests native journaling where qualified and exact comparison elsewhere.</summary>
    PreferredJournal,

    /// <summary>The unversioned journal snapshot with the original capture triggers.</summary>
    LegacyJournal,

    /// <summary>The directed host with transactional change capture enabled.</summary>
    Journal,

    /// <summary>The journal-enabled host after a physical endpoint rename.</summary>
    RenamedJournal,
}
