using FinQueryAgent.Application.Contracts;
using FinQueryAgent.Domain.Common;

namespace FinQueryAgent.Application.Abstractions;

public interface IReadOnlySqlExecutor
{
    Task<Result<SqlQueryExecutionResult>> ExecuteSelectAsync(
        long telegramUserId,
        string validatedSql,
        CancellationToken cancellationToken = default);
}