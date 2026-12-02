namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphPrivateProofInitializationScope
{
    private sealed class CurrentRootVisitor : ExpressionVisitor
    {
        private readonly ISqlGenerationHelper _helper;
        private readonly MySqlGraphPrivateProofInitializationScope _owner;

        private readonly Dictionary<SelectExpression, SelectExpression> _selects;

        public CurrentRootVisitor(
            MySqlGraphPrivateProofInitializationScope owner,
            ISqlGenerationHelper helper
        )
        {
            _owner = owner;
            _helper = helper;
            _selects = new Dictionary<SelectExpression, SelectExpression>(ReferenceEqualityComparer.Instance);
        }

        protected override Expression VisitExtension(
            Expression node
        )
        {
            if (node is ShapedQueryExpression shaped)
            {
                var query = Visit(shaped.QueryExpression);
                var shaper = Visit(shaped.ShaperExpression);

                return shaped.Update(query, shaper);
            }

            if (node is SelectExpression select)
            {
                var currentSelect = (SelectExpression)base.VisitExtension(select);
                if (!ReferenceEquals(select, currentSelect))
                {
                    _selects.Add(select, currentSelect);
                }

                return currentSelect;
            }

            if (node is ProjectionBindingExpression { QueryExpression: SelectExpression original } binding
                && _selects.TryGetValue(original, out var updated))
            {
                return binding.ProjectionMember is { } member
                    ? new ProjectionBindingExpression(updated, member, binding.Type)
                    : new ProjectionBindingExpression(updated, binding.Index!.Value, binding.Type);
            }

            if (node is not TableExpression table)
            {
                return base.VisitExtension(node);
            }

            _owner.RequireCurrent(_owner._frame, _owner._binding);
            if (!_owner._tables.Contains(table.Table))
            {
                throw Invalid("A current initializer predicate reads a table outside its held native closure.");
            }

            var columns = table.Table.Columns.Select(column => _helper.DelimitIdentifier(column.Name));
            var sql = $$"""
                SELECT {{string.Join(", ", columns)}} FROM {{
                    _helper.DelimitIdentifier(table.Table.Name, table.Table.Schema)
                }} LOCK IN SHARE MODE
                """;

            TableExpressionBase current = new FromSqlExpression(
                table.Alias,
                table.Table,
                sql,
                Expression.Constant(Array.Empty<object>()));

            // WHY: Reapply table-root annotations one at a time while replacing its SQL expression.
            // ReSharper disable once LoopCanBeConvertedToQuery
            foreach (var annotation in table.GetAnnotations())
            {
                current = current.AddAnnotation(annotation.Name, annotation.Value);
            }

            return current;
        }
    }
}
