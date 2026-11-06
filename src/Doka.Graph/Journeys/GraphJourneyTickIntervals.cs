namespace Doka.Graph;

/// <summary>Owns a nonempty inclusive integer departure interval on the native tick axis.</summary>
internal readonly record struct GraphJourneyTickInterval(
    long First,
    long Last
)
{
    internal bool Contains(
        long value
    ) => value >= First && value <= Last;
}

/// <summary>Solves signed affine inequalities without projecting true bounds into infinity sentinels.</summary>
internal static class GraphJourneyTickIntervals
{
    /// <summary>Computes mathematical floor for either numerator sign and a positive denominator.</summary>
    internal static BigInteger Floor(
        BigInteger numerator,
        BigInteger denominator,
        GraphExecutionObservations? observations = null
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(denominator.Sign);
        var quotient = BigInteger.DivRem(numerator, denominator, out var remainder);

        var result = remainder.Sign < 0
            ? quotient - 1
            : quotient;

        if (observations is not null)
        {
            observations.ObserveMagnitude(GraphObservationNumeric.InverseIntermediate, numerator);
            observations.ObserveMagnitude(GraphObservationNumeric.InverseIntermediate, denominator);
            observations.ObserveMagnitude(GraphObservationNumeric.InverseIntermediate, quotient);
            observations.ObserveMagnitude(GraphObservationNumeric.InverseIntermediate, remainder);
            observations.ObserveMagnitude(GraphObservationNumeric.InverseIntermediate, result);
        }

        return result;
    }

    /// <summary>Computes mathematical ceiling without floating point or numerator adjustment overflow.</summary>
    internal static BigInteger Ceiling(
        BigInteger numerator,
        BigInteger denominator,
        GraphExecutionObservations? observations = null
    )
        => -Floor(-numerator, denominator, observations);

    /// <summary>Intersects alpha*s&lt;=beta, including negative and zero slopes.</summary>
    internal static bool Restrict(
        ref BigInteger first,
        ref BigInteger last,
        BigInteger alpha,
        BigInteger beta,
        GraphExecutionObservations? observations = null
    )
    {
        if (observations is not null)
        {
            observations.ObserveMagnitude(GraphObservationNumeric.InverseIntermediate, alpha);
            observations.ObserveMagnitude(GraphObservationNumeric.InverseIntermediate, beta);
        }

        if (alpha.Sign > 0)
        {
            last = BigInteger.Min(last, Floor(beta, alpha, observations));
        }
        else if (alpha.Sign < 0)
        {
            first = BigInteger.Max(first, Ceiling(-beta, -alpha, observations));
        }
        else if (beta.Sign < 0)
        {
            return false;
        }

        return first <= last;
    }

    /// <summary>Intersects a native departure family with its actual true duration and arrival constraints.</summary>
    internal static GraphJourneyTickInterval? Solve(
        GraphJourneyTickInterval domain,
        in GraphDurationContribution contribution,
        GraphJourneyTemporalRange? target = null,
        BigInteger? maximumArrival = null,
        BigInteger? minimumArrival = null,
        BigInteger? throughEnd = null,
        BigInteger? maximumDuration = null,
        BigInteger? minimumDuration = null,
        GraphExecutionObservations? observations = null
    )
    {
        observations?.RecordWork(GraphObservationMetric.IntervalInversions);
        BigInteger first = domain.First;
        BigInteger last = domain.Last;
        var function = contribution.Function;
        BigInteger p = function.ChangeTicks;
        BigInteger q = function.ElapsedTicks;
        var c = function.Intercept - p * contribution.OriginShift;
        var h = p + q;
        if (observations is not null)
        {
            observations.ObserveMagnitude(GraphObservationNumeric.InverseIntermediate, c);
            observations.ObserveMagnitude(GraphObservationNumeric.InverseIntermediate, h);
        }

        if (contribution.Domain.StartInclusive is { } start)
        {
            first = BigInteger.Max(first, start);
        }

        if (contribution.Domain.EndExclusive is { } end)
        {
            last = BigInteger.Min(last, end - 1);
        }

        if (first > last
            || !Restrict(ref first, ref last, -p, c, observations))
        {
            return null;
        }

        if (target?.StartInclusive is { } lower
            && !Restrict(ref first, ref last, -h, c - q * (lower - 1) - 1, observations))
        {
            return null;
        }

        if (target?.EndExclusive is { } upper
            && !Restrict(ref first, ref last, h, q * (upper - 1) - c, observations))
        {
            return null;
        }

        if (maximumArrival is { } maximum
            && !Restrict(ref first, ref last, h, q * maximum - c, observations))
        {
            return null;
        }

        if (minimumArrival is { } minimum
            && !Restrict(ref first, ref last, -h, c - q * (minimum - 1) - 1, observations))
        {
            return null;
        }

        if (throughEnd is { } through
            && !Restrict(ref first, ref last, h, q * through - c, observations))
        {
            return null;
        }

        if (maximumDuration is { } durationMaximum
            && !Restrict(ref first, ref last, p, q * durationMaximum - c, observations))
        {
            return null;
        }

        if (minimumDuration is { } durationMinimum
            && !Restrict(ref first, ref last, -p, c - q * (durationMinimum - 1) - 1, observations))
        {
            return null;
        }

        return new GraphJourneyTickInterval((long)first, (long)last);
    }

    /// <summary>Finds a family's exact minimum endpoint under the requested lifted objective.</summary>
    internal static long BestEndpoint(
        GraphJourneyTickInterval interval,
        in GraphDurationContribution contribution,
        bool initialFastest,
        GraphExecutionObservations? observations = null
    )
    {
        var slope = contribution.Function.ChangeTicks
            + (initialFastest
                ? BigInteger.Zero
                : contribution.Function.ElapsedTicks);

        observations?.ObserveMagnitude(GraphObservationNumeric.InverseIntermediate, slope);

        return slope.Sign < 0
            ? interval.Last
            : interval.First;
    }

    /// <summary>Clips only a departure axis, after preserving any separate wide-arrival obligation.</summary>
    internal static GraphJourneyTickInterval? Intersect(
        GraphJourneyTickInterval left,
        BigInteger? start,
        BigInteger? end
    )
    {
        var first = start is { } lower
            ? BigInteger.Max(left.First, lower)
            : left.First;

        var last = end is { } upper
            ? BigInteger.Min(left.Last, upper - 1)
            : left.Last;

        return first <= last
            ? new GraphJourneyTickInterval((long)first, (long)last)
            : null;
    }
}
