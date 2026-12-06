using FinQueryAgent.Domain.Entities;

namespace FinQueryAgent.Application.Abstractions;

public sealed record AiRuntimeInfo(string Provider, string ModelName);

public interface IQueryLogRepository
{
    Task AddAsync(QueryLog log, CancellationToken cancellationToken = default);
}