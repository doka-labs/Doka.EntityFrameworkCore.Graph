namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphLocalEdgeMutationTests
{
    /// <summary>Records each actual typed getter invocation without capturing mutable values in the mapping.</summary>
    public sealed class OptionalValues
    {
        private readonly int _mode;
        private readonly string _supplied;
        private readonly long _suppliedTenant;

        public OptionalValues(
            int mode,
            string supplied = "value",
            long suppliedTenant = 0L
        )
        {
            _mode = mode;
            _supplied = supplied;
            _suppliedTenant = suppliedTenant;
        }

        /// <summary>Gets the number of payload evaluations in this request.</summary>
        public int PayloadReads { get; private set; }

        /// <summary>Gets the number of tenant evaluations in this request.</summary>
        public int TenantReads { get; private set; }

        /// <summary>Gets an optional independent Host getter failure used by the negative control.</summary>
        public Exception? Failure { get; init; }

        /// <summary>Gets omitted, explicitly null or explicitly supplied payload data.</summary>
        public GraphValue<string?> Payload
        {
            get
            {
                PayloadReads++;

                if (Failure is { } failure)
                {
                    throw failure;
                }

                return _mode switch
                {
                    0 => GraphValue.Omitted<string?>(),
                    1 => GraphValue.Specified<string?>(null),
                    _ => GraphValue.Specified<string?>(_supplied),
                };
            }
        }

        /// <summary>Gets an omitted or explicitly supplied tenant value, including zero.</summary>
        public GraphValue<long> Tenant
        {
            get
            {
                TenantReads++;

                return _mode == 2
                    ? GraphValue.Specified(_suppliedTenant)
                    : GraphValue.Omitted<long>();
            }
        }
    }
}
