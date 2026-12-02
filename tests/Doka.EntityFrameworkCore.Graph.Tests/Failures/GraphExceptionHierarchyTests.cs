namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Checks common mapping and query failures against the same Core hierarchy and precise diagnostics.</summary>
public sealed class GraphExceptionHierarchyTests
{
    [Theory]
    [InlineData(GraphMappingFailureReason.InvalidModel, "GX-MODEL-INVALIDMODEL")]
    [InlineData(GraphMappingFailureReason.MissingMapping, "GX-MODEL-MISSINGMAPPING")]
    [InlineData(GraphMappingFailureReason.CanonicalKeyTypeMismatch, "GX-MODEL-CANON")]
    [InlineData(GraphMappingFailureReason.UnmappedProperty, "GX-MODEL-UNMAPPEDPROPERTY")]
    [InlineData(GraphMappingFailureReason.EndpointIdentityMismatch, "GX-MODEL-ENDPOINTIDENTITYMISMATCH")]
    [InlineData(GraphMappingFailureReason.PrivateProofConflict, "GX-PRIVATE-CONFLICT")]
    [InlineData(GraphMappingFailureReason.PrivateProofIncomplete, "GX-PRIVATE-INCOMPLETE")]
    [InlineData(GraphMappingFailureReason.ProtectedWrite, "GX-MODEL-PROTECTEDWRITE")]
    [InlineData(GraphMappingFailureReason.RequiredValueMissing, "GX-MODEL-REQUIREDVALUEMISSING")]
    [InlineData(GraphMappingFailureReason.NativeFacetUnsupported, "GX-MODEL-NATIVEFACETUNSUPPORTED")]
    [InlineData(GraphMappingFailureReason.SchemaConflict, "GX-MODEL-SCHEMACONFLICT")]
    [InlineData(GraphMappingFailureReason.CompiledProfileUnsupported, "GX-COMPILED-PROFILE")]
    [InlineData(GraphMappingFailureReason.InvalidManifest, "GX-MANIFEST")]
    [InlineData(GraphMappingFailureReason.ModelChangedAfterQualification, "GX-MODEL-CHANGED")]
    [InlineData(GraphMappingFailureReason.ContextCapture, "GX-MODEL-CONTEXTCAPTURE")]
    public void Constructor_Mapping_RetainsPreciseReasonAndEveryExistingDiagnosticString(
        GraphMappingFailureReason reason,
        string expectedDiagnostic
    )
    {
        // Arrange
        const string? message = "Mapping contract failed.";

        // Act
        var failure = new GraphMappingException(reason, message);
        GraphException common = failure;

        // Assert
        Assert.Equal(GraphErrorCode.ConfigurationInvalid, common.Code);
        Assert.Equal(reason, failure.Reason);
        Assert.Equal(expectedDiagnostic, failure.DiagnosticCode);
        Assert.Equal(message, common.Message);
        Assert.IsType<InvalidOperationException>(common, exactMatch: false);
    }

    [Fact]
    public void Constructor_UnclassifiedMappingConstructor_RetainsInvalidModelDiagnostic()
    {
        // Arrange
        const string? message = "Unclassified mapping failure.";

        // Act
        var failure = new GraphMappingException(message);

        // Assert
        Assert.Equal(GraphErrorCode.ConfigurationInvalid, failure.Code);
        Assert.Equal(GraphMappingFailureReason.InvalidModel, failure.Reason);
        Assert.Equal("GX-MODEL-INVALIDMODEL", failure.DiagnosticCode);
    }

    [Theory]
    [InlineData(GraphQueryFailureReason.UnsupportedCombination, GraphErrorCode.OperationUnsupported)]
    [InlineData(GraphQueryFailureReason.QualificationUndetermined, GraphErrorCode.ExecutionPrerequisiteMissing)]
    [InlineData(GraphQueryFailureReason.MissingExecutor, GraphErrorCode.ExecutionPrerequisiteMissing)]
    [InlineData(GraphQueryFailureReason.ProviderMismatch, GraphErrorCode.ExecutionPrerequisiteMissing)]
    [InlineData(GraphQueryFailureReason.InvalidRequest, GraphErrorCode.InvalidData)]
    [InlineData(GraphQueryFailureReason.InvalidPosition, GraphErrorCode.InvalidPosition)]
    [InlineData(GraphQueryFailureReason.IncompatibleReadView, GraphErrorCode.ExecutionPrerequisiteMissing)]
    [InlineData(GraphQueryFailureReason.OverlappingOperation, GraphErrorCode.ExecutionPrerequisiteMissing)]
    [InlineData(GraphQueryFailureReason.SessionChanged, GraphErrorCode.ExecutionPrerequisiteMissing)]
    [InlineData(GraphQueryFailureReason.SourceIdentityConflict, GraphErrorCode.InvalidData)]
    [InlineData(GraphQueryFailureReason.EndpointIntegrityViolation, GraphErrorCode.InvalidData)]
    [InlineData(GraphQueryFailureReason.CleanupRequiresHostAbort, GraphErrorCode.ExecutionPrerequisiteMissing)]
    public void Constructor_Query_RetainsPreciseReasonWithinTheSharedCategory(
        GraphQueryFailureReason reason,
        GraphErrorCode expectedCode
    )
    {
        // Arrange
        const string? message = "Query qualification failed.";

        // Act
        var failure = new GraphQueryException(reason, message);
        GraphException common = failure;

        // Assert
        Assert.Equal(expectedCode, common.Code);
        Assert.Equal(reason, failure.Reason);
        Assert.Equal(message, common.Message);
        Assert.IsType<InvalidOperationException>(common, exactMatch: false);
    }

    /// <summary>Preserves a classified schema failure's original cause for host diagnostics.</summary>
    [Fact]
    public void Constructor_SchemaQualification_RetainsTheOriginalCause()
    {
        // Arrange
        var cause = new InvalidOperationException("The mapped column is absent.");
        const string? message = "The mapped source no longer matches its installed columns.";

        // Act
        var failure = new GraphQueryException(GraphQueryFailureReason.UnsupportedCombination, message, cause);

        // Assert
        Assert.Equal(GraphQueryFailureReason.UnsupportedCombination, failure.Reason);
        Assert.Equal(GraphErrorCode.OperationUnsupported, failure.Code);
        Assert.Equal(message, failure.Message);
        Assert.Same(cause, failure.InnerException);
    }

    /// <summary>Requires an actual original cause when the schema-qualification overload is selected.</summary>
    [Fact]
    public void Constructor_SchemaQualification_RejectsAMissingCause()
    {
        // Arrange
        const GraphQueryFailureReason reason = GraphQueryFailureReason.UnsupportedCombination;

        // Act
        var error = Record.Exception(() => new GraphQueryException(reason, "Schema mismatch.", null!));

        // Assert
        Assert.Equal(
            "innerException",
            Assert.IsType<ArgumentNullException>(error)
                .ParamName);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(15)]
    [InlineData(int.MaxValue)]
    public void Constructor_UnknownMappingReason_IsRejected(
        int value
    )
    {
        // Arrange
        var reason = (GraphMappingFailureReason)value;

        // Act
        var error = Record.Exception(() => new GraphMappingException(reason, "Invalid reason."));

        // Assert
        var failure = Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.Equal("reason", failure.ParamName);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(12)]
    [InlineData(int.MaxValue)]
    public void Constructor_UnknownQueryReason_IsRejected(
        int value
    )
    {
        // Arrange
        var reason = (GraphQueryFailureReason)value;

        // Act
        var error = Record.Exception(() => new GraphQueryException(reason, "Invalid reason."));

        // Assert
        var failure = Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.Equal("reason", failure.ParamName);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void GraphExceptionHierarchy_CommonExceptions_RejectNullMessagesThroughTheCoreContract(
        int constructor
    )
    {
        // Arrange
        Func<Exception> create = constructor switch
        {
            0 => () => new GraphMappingException(null!),
            1 => () => new GraphMappingException(GraphMappingFailureReason.InvalidModel, null!),
            _ => () => new GraphQueryException(GraphQueryFailureReason.InvalidRequest, null!),
        };

        // Act
        var error = Record.Exception(create);

        // Assert
        var failure = Assert.IsType<ArgumentNullException>(error);
        Assert.Equal("message", failure.ParamName);
    }
}
