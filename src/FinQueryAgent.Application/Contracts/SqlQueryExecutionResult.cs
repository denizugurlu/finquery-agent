namespace FinQueryAgent.Application.Contracts;

public sealed record SqlQueryExecutionResult(
    IReadOnlyList<string> Columns,
    IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows,
    int ElapsedMs,
    bool WasTruncated);