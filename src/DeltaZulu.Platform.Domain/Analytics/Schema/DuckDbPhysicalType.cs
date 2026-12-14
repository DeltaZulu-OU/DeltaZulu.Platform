namespace DeltaZulu.Platform.Domain.Analytics.Schema;

/// <summary>
/// A native DuckDB physical column type, including the parameters supported by
/// the existing logical registry. It carries no SQL supplied by callers.
/// </summary>
public sealed record DuckDbPhysicalType
{
    private DuckDbPhysicalType(DuckDbType kind, int? precision = null, int? scale = null,
        LogicalTimestampPrecision? timestampPrecision = null)
    {
        Kind = kind;
        Precision = precision;
        Scale = scale;
        TimestampPrecision = timestampPrecision;
    }

    public DuckDbType Kind { get; }
    public int? Precision { get; }
    public int? Scale { get; }
    public LogicalTimestampPrecision? TimestampPrecision { get; }

    public static DuckDbPhysicalType Scalar(DuckDbType kind)
    {
        if (!Enum.IsDefined(kind))
            throw new ArgumentOutOfRangeException(nameof(kind));
        return new(kind);
    }

    public static DuckDbPhysicalType Decimal(int precision, int scale)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(precision, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(precision, 38);
        ArgumentOutOfRangeException.ThrowIfNegative(scale);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(scale, precision);
        return new(DuckDbType.Decimal, precision, scale);
    }

    public static DuckDbPhysicalType Timestamp(LogicalTimestampPrecision precision)
    {
        if (!Enum.IsDefined(precision))
            throw new ArgumentOutOfRangeException(nameof(precision));
        return new(DuckDbType.Timestamp, timestampPrecision: precision);
    }

    public string ToSql() =>
        Kind == DuckDbType.Decimal && Precision is int precision
            ? FormattableString.Invariant($"DECIMAL({precision},{Scale})")
            : TimestampPrecision switch
            {
                LogicalTimestampPrecision.Milliseconds => "TIMESTAMP_MS",
                LogicalTimestampPrecision.Nanoseconds => "TIMESTAMP_NS",
                _ => Kind.ToSql()
            };
}
