namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphObservedProjectionTests
{
    /// <summary>Rejects an unconsumed entity or foreign source without substituting a same-name variable.</summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task RemapObserved_OperandBinding_RejectsForeignSourcesMissingFieldsAndBareEntityUses(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        var definition = GraphModelMapping.Get(context.Model, typeof(ObservedGraph));
        var layout = Layout(definition, typeof(Relationship));
        var original = Expression.Parameter(typeof(Principal), "original");
        var foreign = Expression.Parameter(typeof(AliasPrincipal), "original");
        var carrier = Expression.Parameter(layout.Fields[0].Carrier.DeclaringType.ClrType, "carrier");

        // Act
        var wrongSource = Record.Exception(() => MySqlGraphSourceQuery.RemapObserved(
            layout,
            foreign,
            carrier,
            Expression.Property(foreign, nameof(AliasPrincipal.DecodedCode))));

        var missingField = Record.Exception(() => MySqlGraphSourceQuery.RemapObserved(
            layout,
            original,
            carrier,
            Expression.Property(original, nameof(PrincipalBase.Visible))));

        var bareEntity = Record.Exception(() => MySqlGraphSourceQuery.RemapObserved(
            layout,
            original,
            carrier,
            Expression.Convert(original, typeof(object))));

        var aliasProperty = Expression.Property(
            Expression.Convert(original, typeof(IStorageAlias)),
            nameof(IStorageAlias.StorageId));

        var otherDeclaration = Record.Exception(() => MySqlGraphSourceQuery.RemapObserved(
            layout,
            original,
            carrier,
            aliasProperty));

        var foreignField = Expression.Field(
            Expression.Convert(
                Expression.Convert(original, typeof(object)),
                typeof(ForeignStorage)),
            nameof(ForeignStorage.StorageId));

        var otherMemberKind = Record.Exception(() => MySqlGraphSourceQuery.RemapObserved(
            layout,
            original,
            carrier,
            foreignField));

        // Assert
        Assert.IsType<GraphQueryException>(wrongSource);
        Assert.IsType<GraphQueryException>(missingField);
        Assert.IsType<GraphQueryException>(bareEntity);
        Assert.IsType<GraphQueryException>(otherDeclaration);
        Assert.IsType<GraphQueryException>(otherMemberKind);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
