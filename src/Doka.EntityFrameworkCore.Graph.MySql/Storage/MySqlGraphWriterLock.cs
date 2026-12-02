namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Selects the actual native row lock; neither choice certifies absent rows or other dependencies.</summary>
internal enum MySqlGraphWriterLock { Share, Update }
