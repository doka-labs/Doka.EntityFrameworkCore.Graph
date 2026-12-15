namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPrivateProofStorageTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    private async Task<HostInspection> ArrangeHostInspectionAsync(
        GraphTestResources resources,
        HostInspectionCase request,
        CancellationToken cancellationToken
    )
    {
        var (target, producer, requestedCheck, requestedInstalledCheck, sqlMode, rejectedValue, installationSqlMode,
            disableChecks) = request;

        var expectedCheck = requestedCheck ?? "`HostNumber` > 0";
        var installedCheck = requestedInstalledCheck ?? expectedCheck;
        var keywordFields = expectedCheck.Contains("`TRUE`", StringComparison.Ordinal)
            || expectedCheck.Contains("`NULL`", StringComparison.Ordinal)
            || installedCheck.Contains("`TRUE`", StringComparison.Ordinal)
            || installedCheck.Contains("`NULL`", StringComparison.Ordinal);

        var database = await _servers.CreateDatabaseAsync(
            target,
            ConfigureStorage,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        resources.Own(database);
        var bootstrap = database.CreateContext();
        resources.Own(bootstrap);
        var original = GraphBinding.Create(bootstrap, typeof(StorageGraph))
            .Descriptor;

        var privateEntity = GraphPrivateProofSchema.Bind(original, original.Sources.Single())
            .Source.Metadata.Name;

        var policy = bootstrap
            .GetService<IEnumerable<IGraphProviderModelPolicy>>()
            .Single();

        var mappings = bootstrap.GetService<ITypeMappingSource>();
        List<string> modelStages = [];
        var options = new DbContextOptionsBuilder<NativeContext>();
        database.ConfigureOptions(options, false, true);
        var context = new NativeContext(options.Options)
        {
            Configuration = model =>
            {
                ConfigureStorage(model);
                GraphModelCompiler.Reconcile((IConventionModel)model.Model, [policy], mappings);
                var reconciled = model.Model.FindEntityType(privateEntity)!;
                modelStages.Add(
                    "after-reconcile:"
                    + reconciled
                        .GetForeignKeys()
                        .Count()
                        .ToString(CultureInfo.InvariantCulture));

                var entity = model.SharedTypeEntity<Dictionary<string, object>>(privateEntity);
                modelStages.Add(
                    "after-adoption:"
                    + entity
                        .Metadata
                        .GetForeignKeys()
                        .Count()
                        .ToString(CultureInfo.InvariantCulture));

                modelStages.Add("same-entity:" + ReferenceEquals(reconciled, entity.Metadata));

                AddHostField(entity, producer, keywordFields, expectedCheck);

                modelStages.Add(
                    "after-field:"
                    + entity
                        .Metadata
                        .GetForeignKeys()
                        .Count()
                        .ToString(CultureInfo.InvariantCulture));
            },
            EngineVersion = database.Target.ServerVersion,
        };

        resources.Own(context);
        database.TrackContext(context);
        await context.Database.OpenConnectionAsync(cancellationToken);

        if (sqlMode is not null)
        {
            await context.Database.ExecuteSqlRawAsync(
                "SET SESSION sql_mode={0}",
                [installationSqlMode ?? sqlMode],
                cancellationToken);
        }

        var addition = HostFieldAddition(producer, keywordFields, installedCheck);

        await MaintenanceFixture.ExecuteAsync(
            context,
            $$"""ALTER TABLE `NativePrivateStorage` ADD {{addition}}""",
            cancellationToken);

        if (sqlMode is not null
            && installationSqlMode != sqlMode)
        {
            await context.Database.ExecuteSqlRawAsync("SET SESSION sql_mode={0}", [sqlMode], cancellationToken);
        }

        var definition = GraphBinding.Create(context, typeof(StorageGraph));
        var binding = GraphPrivateProofSchema.Bind(definition.Descriptor, definition.Descriptor.Sources.Single());

        var enforcement = rejectedValue is null
            ? null
            : await ArrangeHostCheckEnforcementAsync(context, binding, rejectedValue, cancellationToken);

        var originalForeignCount = GraphPrivateProofSchema
            .Bind(original, original.Sources.Single())
            .Source
            .Metadata
            .GetForeignKeys()
            .Count();

        var expectedForeign = DescribeForeignKeys(binding.Source.Metadata);

        var installedConstraints = await ConstraintInventoryAsync(context, binding.Source.Metadata, cancellationToken);

        var installedClause = producer is "check"
            ? await ReadCheckClauseAsync(context, "NativePrivateStorage", "HostPositive", false, cancellationToken)
            : null;

        var installedClauseHex = producer is "check"
            ? await ReadCheckClauseAsync(context, "NativePrivateStorage", "HostPositive", true, cancellationToken)
            : null;

        if (disableChecks)
        {
            await MaintenanceFixture.ExecuteAsync(
                context,
                MySqlTestSessionFacts.IsMariaDb(context)
                    ? "SET SESSION check_constraint_checks=OFF"
                    : "ALTER TABLE `NativePrivateStorage` ALTER CHECK `HostPositive` NOT ENFORCED",
                cancellationToken);
        }

        var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        resources.Own(transaction);
        var execution = new GraphExecutionScope(definition.QueryOptions, cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        var frame = await MySqlGraphMutationScope.OpenAsync(definition, execution, facts, cancellationToken);

        resources.Own(frame);
        var range = resources.OwnSynchronous(
            await MySqlGraphPhysicalSource.AcquireAsync(
                frame,
                binding.Source.Metadata,
                new Dictionary<IProperty, object?> { [binding.Address[0]] = 7L },
                cancellationToken));

        var evidence = JsonSerializer.Serialize(
            new
            {
                producer,
                expectedCheck,
                installedCheck,
                sqlMode,
                rejectedValue,
                disableChecks,
                modelStages,
                originalForeignCount,
                expectedForeign,
                installedConstraints,
                installedClause,
                installedClauseHex,
            });

        return new HostInspection(
            database,
            context,
            definition,
            binding,
            frame,
            range,
            producer is "check"
                ? expectedCheck
                : null,
            enforcement,
            evidence);
    }

    private static void AddHostField(
        EntityTypeBuilder<Dictionary<string, object>> entity,
        string producer,
        bool keywordFields,
        string expectedCheck
    )
    {
        if (producer is "default")
        {
            entity
                .Property<string>("HostDefault")
                .HasMaxLength(64)
                .IsRequired()
                .HasDefaultValue("kept");
        }
        else if (producer is "computed")
        {
            entity
                .Property<string>("HostComputed")
                .HasMaxLength(64)
                .IsRequired(false)
                .HasComputedColumnSql("'kept'", stored: true);
        }
        else if (producer is "check")
        {
            entity
                .Property<long>("HostNumber")
                .HasDefaultValue(1L);

            if (keywordFields)
            {
                entity
                    .Property<long>("TRUE")
                    .HasDefaultValue(1L);

                entity
                    .Property<long>("NULL")
                    .HasDefaultValue(1L);
            }

            entity.ToTable("NativePrivateStorage", table => table.HasCheckConstraint("HostPositive", expectedCheck));
        }
        else
        {
            entity
                .Property<long?>("HostNullable")
                .ValueGeneratedNever();
        }
    }

    private static string HostFieldAddition(
        string producer,
        bool keywordFields,
        string installedCheck
    )
    {
        return producer switch
        {
            "default" => "`HostDefault` varchar(64) NOT NULL DEFAULT 'kept'",
            "computed" => "`HostComputed` varchar(64) GENERATED ALWAYS AS ('kept') STORED",
            "check" => $$"""
                `HostNumber` bigint NOT NULL DEFAULT 1, {{(keywordFields
                    ? "ADD `TRUE` bigint NOT NULL DEFAULT 1, ADD `NULL` bigint NOT NULL DEFAULT 1, "
                    : "")}}ADD CONSTRAINT `HostPositive` CHECK ({{installedCheck}})
                """,
            _ => "`HostNullable` bigint NULL",
        };
    }

    private static object[] DescribeForeignKeys(
        IEntityType entity
    )
    {
        return entity
            .GetForeignKeys()
            .Select(object (foreign) => new
            {
                dependent = foreign
                    .Properties
                    .Select(property => property.Name)
                    .ToArray(),
                principal = foreign.PrincipalEntityType.Name,
                key = foreign
                    .PrincipalKey
                    .Properties
                    .Select(property => property.Name)
                    .ToArray(),
            })
            .ToArray();
    }

    private static async Task<HostCheckEnforcement> ArrangeHostCheckEnforcementAsync(
        NativeContext context,
        GraphPrivateProofSchema.Binding binding,
        string rejectedValue,
        CancellationToken cancellationToken
    )
    {
        const string acceptedValue = "accepted";
        await InsertOwnerAsync(context, 1, acceptedValue, cancellationToken);
        await InsertOwnerAsync(context, 2, rejectedValue, cancellationToken);
        var accepted = await Record.ExceptionAsync(() => InsertProofAsync(
            context,
            binding,
            acceptedValue,
            cancellationToken));

        var rejected = await Record.ExceptionAsync(() => InsertProofAsync(
            context,
            binding,
            rejectedValue,
            cancellationToken));

        var storedCode = await ScalarTextAsync(
            context,
            "SELECT HEX(`Code`) FROM `PrivateStorageOwners` WHERE `Id`=2",
            cancellationToken);

        var proofRows = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `NativePrivateStorage`",
            cancellationToken);

        return new HostCheckEnforcement(
            rejectedValue,
            MySqlTestSessionFacts.IsMariaDb(context)
                ? 4025
                : 3819,
            accepted,
            rejected,
            storedCode,
            proofRows);
    }

    private static async Task InsertOwnerAsync(
        NativeContext context,
        int id,
        string code,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = "INSERT INTO `PrivateStorageOwners` (`Id`,`Code`) VALUES (@id,@code)";
        var identity = command.CreateParameter();
        identity.ParameterName = "@id";
        identity.Value = id;
        command.Parameters.Add(identity);
        var value = command.CreateParameter();
        value.ParameterName = "@code";
        value.Value = code;
        command.Parameters.Add(value);
        await PrepareAsync(command, cancellationToken);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task InsertProofAsync(
        NativeContext context,
        GraphPrivateProofSchema.Binding binding,
        string code,
        CancellationToken cancellationToken
    )
    {
        if (binding.Address.Count != 2)
        {
            throw new InvalidOperationException("The private storage binding must keep its two address columns.");
        }

        var properties = binding
            .Address
            .Concat(binding.Components)
            .ToArray();

        var values = new object?[] { 7L, code }
            .Concat(binding.Components.Select(_ => (object?)Guid.Empty))
            .ToArray();

        var table = StoreObjectIdentifier.Table(
            binding.Source.Metadata.GetTableName()!,
            binding.Source.Metadata.GetSchema());

        var helper = context.GetService<ISqlGenerationHelper>();
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        var names = new string[properties.Length];
        var parameters = new string[properties.Length];

        for (var index = 0; index < properties.Length; index++)
        {
            var property = properties[index];
            names[index] = helper.DelimitIdentifier(property.GetColumnName(table)!);
            parameters[index] = $$"""@value{{index.ToString(CultureInfo.InvariantCulture)}}""";
            command.Parameters.Add(
                property
                    .GetRelationalTypeMapping()
                    .CreateParameter(command, parameters[index], values[index], property.IsNullable));
        }

        command.CommandText = $$"""
            INSERT INTO {{helper.DelimitIdentifier(table.Name, table.Schema)}} ({{string.Join(',', names)}})
            VALUES ({{string.Join(',', parameters)}})
            """;

        await PrepareAsync(command, cancellationToken);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
