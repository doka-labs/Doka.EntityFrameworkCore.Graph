namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Owns closed ordinary-query execution and native scalars before any model reader customization.</summary>
internal static partial class MySqlGraphOrdinarySourceRead
{
    /// <summary>Consumes one prepared query and publishes only an original-native, completely closed page.</summary>
    internal static ValueTask<Page?> OpenAsync(
        MySqlGraphDirectQuery query,
        CancellationToken cancellationToken
    ) => Page.ReadAsync(query, cancellationToken);

    /// <summary>Streams the sole original-native operational sequence before a point relation is admitted.</summary>
    internal static async Task ValidatePointsAsync(
        MySqlGraphDirectQuery.PointRelation relation,
        CancellationToken cancellationToken
    )
    {
        var frame = relation.Frame;
        using var loan = frame.BeginNativeScalarObservation(cancellationToken);
        using var concurrency = EnterConcurrency(frame);
        RelationalDataReader? reader = null;
        MySqlDataReader? original = null;
        Exception? failure = null;

        try
        {
            relation.RequireCurrent();
            var dispatched = await MySqlGraphCommand
                .ReadOrdinaryPointsAsync(relation, cancellationToken)
                .ConfigureAwait(false);

            reader = dispatched.Reader;
            relation.RequireCurrent();
            var native = dispatched.NativeReader
                ?? throw Unqualified(
                    "The point relation requires its genuine original native sequence reader.");

            original = native;

            var carrier = native.FieldCount == 1
                ? native.GetFieldType(0)
                : null;

            if (native.FieldCount != 1
                || (carrier != typeof(long)
                    && (carrier != typeof(int)
                        || !StringComparer.Ordinal.Equals(native.GetDataTypeName(0), "INT")))
                || !StringComparer.Ordinal.Equals(native.GetName(0), relation.SequenceName))
            {
                throw Unqualified("The native point witness differs from its closed sequence layout.");
            }

            var count = 0;

            while (await native
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                loan.RequireScalarCurrent(frame, cancellationToken);
                frame.Execution.AcquireTransition();

                // WHY: The reader is not sequential, so ReadAsync has the row in memory and the synchronous getter does
                // not block; the async overload would only add a state machine per cell.
                // https://learn.microsoft.com/dotnet/api/system.data.common.dbdatareader.isdbnullasync
                if (count >= relation.ExpectedCount
                    || native.IsDBNull(0)
                    || native.GetInt64(0) != count)
                {
                    throw Unqualified("The native point relation has missing, extra or nonunique page ordinals.");
                }

                count++;
            }

            if (count != relation.ExpectedCount
                || await native
                    .NextResultAsync(cancellationToken)
                    .ConfigureAwait(false))
            {
                throw Unqualified("The native point relation lost its exact complete page sequence.");
            }

            relation.RequireCurrent();
            loan.RequireScalarCurrent(frame, cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await MySqlGraphMutationCleanup
            .DisposeAsync(frame.Boundary, reader, failure)
            .ConfigureAwait(false);

        if (failure is null
            && original is { IsClosed: false })
        {
            failure = Unqualified("The point witness cleanup did not close its original native reader.");
        }

        GraphReadCleanup.Throw(failure);
        loan.RequireScalarCurrent(frame, cancellationToken);
        relation.RequireCurrent();
    }

    private static ConcurrencyDetectorCriticalSectionDisposer? EnterConcurrency(
        MySqlGraphMutationScope frame
    )
    {
        var options = frame
            .Lease
            .Context
            .GetService<IDbContextOptions>()
            .FindExtension<CoreOptionsExtension>();

        return options?.ThreadSafetyChecksEnabled is not false
            ? frame
                .Lease
                .Context
                .GetService<IConcurrencyDetector>()
                .EnterCriticalSection()
            : null;
    }

    private static void ValidateLayout(
        MySqlGraphDirectQuery query,
        MySqlDataReader reader
    )
    {
        var staged = query.ObservedRelation;

        if (reader.FieldCount
            != query.Origins.Count
            + query.Models.Count
            + (staged is null
                ? 0
                : 1)
            || query.Properties.Count != query.UseOrdinals.Count)
        {
            throw Unqualified("The native source differs from its closed direct-column layout.");
        }

        ValidateStageLayout(query, reader, staged);
        ValidateModelFields(query, reader);
        ValidateOriginFields(query, reader, staged);
        ValidateSourceUses(query, staged);
    }

    /// <summary>Checks operational stage sequencing independently of origin and model field carriers.</summary>
    private static void ValidateStageLayout(
        MySqlGraphDirectQuery query,
        MySqlDataReader reader,
        MySqlGraphObservedRelation? staged
    )
    {
        if (staged is not null)
        {
            var sequence = query.StageSequence;

            if (query.Models.Count != 0
                || sequence is null
                || sequence.ClrType != typeof(long)
                || !NativeSequence(reader, query.Origins.Count, sequence.Name))
            {
                throw Unqualified("The observed stage lost its closed operational sequence projection.");
            }

            RequireStageFields(query.Frame, query.Definition, query.Source, query.Properties, staged, staged.Domains);
        }
        else if (query.StageSequence is not null)
        {
            throw Unqualified("An ordinary source cannot manufacture an observed-stage sequence.");
        }
    }

    /// <summary>Checks the closed model projection against its actual mapped field names and ordinals.</summary>
    private static void ValidateModelFields(
        MySqlGraphDirectQuery query,
        MySqlDataReader reader
    )
    {
        // WHY: ValidateLayout checks query.Models in stored order and stops at the first invalid coordinate.
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < query.Models.Count; index++)
        {
            var model = query.Models[index];

            if (model.Ordinal != query.Origins.Count + index
                || !StringComparer.Ordinal.Equals(reader.GetName(model.Ordinal), model.ExpectedName)
                || !ReferenceEquals(model.Property.DeclaringType.Model, query.Source.Metadata.Model))
            {
                throw Unqualified("An ordinary model field differs from its closed direct-column layout.");
            }
        }
    }

    /// <summary>Checks native wire carriers and their actual binary column witnesses.</summary>
    private static void ValidateOriginFields(
        MySqlGraphDirectQuery query,
        MySqlDataReader reader,
        MySqlGraphObservedRelation? staged
    )
    {
        for (var index = 0; index < query.Origins.Count; index++)
        {
            var origin = query.Origins[index];

            var actual = reader.GetFieldType(index);
            var binaryGuid = BinaryGuid(origin);
            var nativeBytes = origin.Kind is MySqlGraphDirectQuery.Carrier.Native
                && origin.WireType == typeof(byte[])
                && actual == typeof(Guid);

            if (origin.Ordinal != index
                || !StringComparer.Ordinal.Equals(reader.GetName(index), origin.ExpectedName)
                || (actual != origin.WireType && !(binaryGuid && actual == typeof(byte[])) && !nativeBytes)
                || origin.TransportMapping.ClrType != origin.WireType
                || (origin.Kind == MySqlGraphDirectQuery.Carrier.Int64 && origin.WireType != typeof(long))
                || (origin.Kind == MySqlGraphDirectQuery.Carrier.Text && origin.WireType != typeof(string))
                || origin.Kind is not (MySqlGraphDirectQuery.Carrier.Native
                    or MySqlGraphDirectQuery.Carrier.Int64
                    or MySqlGraphDirectQuery.Carrier.Text))
            {
                throw Unqualified(
                    "An ordinary source field differs from its qualified native wire carrier: "
                    + origin.Property.DeclaringType.Name
                    + "."
                    + origin.Property.Name
                    + " at "
                    + index.ToString(CultureInfo.InvariantCulture)
                    + "; name="
                    + reader.GetName(index)
                    + "; expectedName="
                    + origin.ExpectedName
                    + "; actualType="
                    + actual.FullName
                    + "; wireType="
                    + origin.WireType.FullName
                    + "; mappingType="
                    + origin.TransportMapping.ClrType.FullName
                    + ".");
            }

            if (nativeBytes)
            {
                if (staged is not null)
                {
                    MySqlGraphNativeBinaryCarrier.RequireStageLayout(
                        query.Frame,
                        staged,
                        staged.Domains,
                        origin,
                        StageCarrier(staged, origin.Property),
                        reader);
                }
                else
                {
                    var columns = query.SourceColumns
                        ?? throw Unqualified("The original binary source requires its held native column witness.");

                    MySqlGraphNativeBinaryCarrier.RequireLayout(
                        query.Frame,
                        query.Definition,
                        query.Source,
                        origin,
                        columns,
                        reader);
                }
            }
        }
    }

    /// <summary>Checks each property use against the actual physical locator and origin inventory.</summary>
    private static void ValidateSourceUses(
        MySqlGraphDirectQuery query,
        MySqlGraphObservedRelation? staged
    )
    {
        var locator = MySqlGraphSourceQuery.Locator(query.Source);

        for (var index = 0; index < query.Properties.Count; index++)
        {
            var ordinal = query.UseOrdinals[index];

            if (ordinal < 0
                || ordinal >= query.Origins.Count
                || !ReferenceEquals(query.Properties[index].DeclaringType.Model, query.Frame.Lease.Context.Model))
            {
                throw Unqualified("A native source use lost its exact current mapped origin.");
            }

            if (staged is null
                && locator.Contains(query.Properties[index])
                && !MySqlGraphIdentityFacts.PhysicalProviderSeekMapping(
                    query
                        .Properties[index]
                        .GetRelationalTypeMapping(),
                    query.Origins[ordinal].WireType))
            {
                throw Unqualified("The original native locator carrier is outside its qualified physical profile.");
            }
        }
    }

    private static bool NativeSequence(
        MySqlDataReader reader,
        int ordinal,
        string name
    )
    {
        var type = reader.GetFieldType(ordinal);

        return StringComparer.Ordinal.Equals(reader.GetName(ordinal), name)
            && (type == typeof(long)
                || (type == typeof(int)
                    && StringComparer.Ordinal.Equals(reader.GetDataTypeName(ordinal), "INT")));
    }

    private static IProperty StageCarrier(
        MySqlGraphObservedRelation relation,
        IProperty property
    )
    {
        // WHY: Return the copied carrier for the first reference-equal origin in the captured stage layout.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var fieldIndex = 0; fieldIndex < relation.Layout.Fields.Count; fieldIndex++)
        {
            var field = relation.Layout.Fields[fieldIndex];

            if (ReferenceEquals(field.Origin, property))
            {
                return field.Carrier;
            }
        }

        throw Unqualified("The observed stage has no copied field for this original source property.");
    }

    private static void RequireStageFields(
        MySqlGraphMutationScope frame,
        GraphModelDescriptor definition,
        GraphSourceDescriptor source,
        IReadOnlyList<IProperty> properties,
        MySqlGraphObservedRelation relation,
        MySqlGraphNativeColumnFacts.StageDomains domains
    )
    {
        relation.RequireCurrent(frame, definition);

        if (!ReferenceEquals(relation.Layout.Source, source)
            || !ReferenceEquals(relation.Domains, domains))
        {
            throw Unqualified("The observed native stage belongs to another source or copied-domain witness.");
        }

        // WHY: Require each selected stage field against the same borrowed source-column owner.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < properties.Count; index++)
        {
            var property = properties[index];
            _ = domains.RequireField(
                frame,
                relation.Binding,
                domains.Table,
                relation.Layout,
                property,
                StageCarrier(relation, property));
        }
    }

    private static bool BinaryGuid(
        MySqlGraphDirectQuery.Origin origin
    ) => origin.WireType == typeof(Guid)
        && MySqlGraphIdentityFacts.ScalarTypeNameBase(origin.Property.GetRelationalTypeMapping())
            is "binary" or "varbinary"
        && (origin.Property.GetRelationalTypeMapping()
                .Converter?.ProviderClrType
            ?? origin.Property.GetRelationalTypeMapping()
                .ClrType)
        == typeof(Guid);

    private static GraphQueryException Unqualified(
        string message
    ) => new(GraphQueryFailureReason.QualificationUndetermined, message);
}
