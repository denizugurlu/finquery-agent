using System.ComponentModel.DataAnnotations;

namespace FinQueryAgent.Infrastructure.Persistence;

public static class DatabaseKeys
{
    public const string App = "db-app";
    public const string ReadOnly = "db-readonly";
}

public sealed class DatabaseOptions
{
    public const string SectionName = "Database";

    [Required(ErrorMessage = "Database:AppConnectionString ayarı zorunludur.")]
    public string AppConnectionString { get; init; } = string.Empty;

    [Required(ErrorMessage = "Database:ReadOnlyConnectionString ayarı zorunludur.")]
    public string ReadOnlyConnectionString { get; init; } = string.Empty;
}