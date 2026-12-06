using System.ComponentModel;

namespace FinQueryAgent.Application.Contracts;

public enum UserIntent
{
    AddTransaction = 1,
    QueryData = 2,
    GeneralHelp = 3
}

public sealed class IntentClassificationDto
{
    [Description("Kullanıcı niyeti: Sadece 'AddTransaction', 'QueryData' veya 'GeneralHelp'.")]
    public string Intent { get; init; } = "GeneralHelp";

    [Description("Bu sınıflandırmanın tek cümlelik kısa gerekçesi.")]
    public string Reason { get; init; } = string.Empty;
}

public sealed class GeneratedSqlDto
{
    [Description("Soru yalnızca salt-okunur SELECT ile transactions tablosundan güvenle yanıtlanabiliyorsa true, aksi hâlde false.")]
    public bool CanAnswer { get; init; }

    [Description("CanAnswer false ise kullanıcıya gösterilecek kısa ve nazik Türkçe açıklama; true ise null.")]
    public string? ExplanationIfCannot { get; init; }

    [Description("CanAnswer true ise yalnızca tek bir PostgreSQL SELECT sorgusu (markdown/kod bloğu olmadan). False ise null.")]
    public string? Sql { get; init; }
}