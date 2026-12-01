namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Distinguishes physical source roles without collapsing participation into host population.</summary>
internal enum GraphSourceKind { Instance, Node, HostNode, Edge, Window, Recurrence, DurationSection }
