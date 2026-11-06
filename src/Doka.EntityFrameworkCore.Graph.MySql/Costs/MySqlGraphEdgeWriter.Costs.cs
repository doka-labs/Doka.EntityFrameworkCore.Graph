namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphEdgeWriter
{
    internal static Task<GraphChangeReceipt> ChangeCostAsync<TGraphKey, TNodeKey, TEdgeKey, TCost>(
        GraphCostChangeRequest<TGraphKey, TNodeKey, TEdgeKey, TCost> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
        where TCost : struct
        => MySqlGraphMutationBoundaryRunner.RunAsync(
            new DataUnit<TGraphKey, TNodeKey, TEdgeKey, TCost>(
                request.Operation,
                (source, execution) => CostClaims(source, execution, request.Name, request.Signed, request.Value),
                cancellationToken),
            cancellationToken);

    private static GraphMutationValues.Claims CostClaims<TCost>(
        GraphSourceDescriptor source,
        GraphExecutionScope execution,
        string name,
        bool signed,
        TCost value
    )
        where TCost : struct
    {
        if (GraphCostQualificationRules.Role(source, name, typeof(TCost), signed) is null)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.UnsupportedCombination,
                "The actual original source does not declare the selected cost type and sign contract.");
        }

        var role = source.Roles.SingleOrDefault(role => role.Kind is GraphRoleKind.CostWrite
                && string.Equals(role.Name, name, StringComparison.Ordinal)
                && role.ValueType == typeof(TCost)
                && role.Properties.Count == 1)
            ?? throw new GraphQueryException(
                GraphQueryFailureReason.UnsupportedCombination,
                "The actual original source has no selected writable exact-cost role.");

        var claims = new GraphMutationValues.Claims(execution);

        try
        {
            claims.Add(role.Properties[0].Metadata, value);

            return claims;
        }
        catch
        {
            claims.Dispose();

            throw;
        }
    }

    private sealed partial class DataUnit<TGraphKey, TNodeKey, TEdgeKey, TData>
    {
        internal DataUnit(
            GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey> operation,
            Func<GraphSourceDescriptor, GraphExecutionScope, GraphMutationValues.Claims> readClaims,
            CancellationToken cancellationToken
        ) : base(operation.Binding, cancellationToken)
        {
            _operation = operation;
            _readClaims = readClaims;
        }
    }
}
