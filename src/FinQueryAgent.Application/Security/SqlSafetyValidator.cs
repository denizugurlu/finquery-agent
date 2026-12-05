using System.Text.RegularExpressions;
using FinQueryAgent.Domain.Common;

namespace FinQueryAgent.Application.Security;

public sealed partial class SqlSafetyValidator
{
    public const int MaxSqlLength = 1500;
    public const int MaxAllowedLimit = 100;

    private static readonly HashSet<string> AllowedTables = new(StringComparer.OrdinalIgnoreCase)
    {
        "transactions",
        "public.transactions"
    };

    public Result<string> ValidateAndSanitize(string? rawSql)
    {
        if (string.IsNullOrWhiteSpace(rawSql))
        {
            return Result<string>.Failure("Üretilen SQL sorgusu boş.");
        }

        string sql = StripMarkdownCodeFences(rawSql).Trim();

        // Sondaki tek isteğe bağlı noktalı virgülü temizle
        if (sql.EndsWith(';'))
        {
            sql = sql[..^1].TrimEnd();
        }

        if (string.IsNullOrWhiteSpace(sql))
        {
            return Result<string>.Failure("Üretilen SQL sorgusu boş.");
        }

        if (sql.Length > MaxSqlLength)
        {
            return Result<string>.Failure($"SQL sorgusu izin verilen uzunluk sınırını ({MaxSqlLength}) aşıyor.");
        }

        // Çoklu sorgu (stacked query) ve SQL yorum enjeksiyonunu kesin reddet
        if (sql.Contains(';') || sql.Contains("--", StringComparison.Ordinal) ||
            sql.Contains("/*", StringComparison.Ordinal) || sql.Contains("*/", StringComparison.Ordinal))
        {
            return Result<string>.Failure("Çoklu SQL ifadesi (;) veya yorum karakterleri (--, /* */) güvenlik nedeniyle reddedildi.");
        }

        // Yalnızca düz SELECT sorgularına izin ver (WITH/CTE içi yazma saldırıları dahil her şey kapalı)
        if (!StartsWithSelectRegex().IsMatch(sql))
        {
            return Result<string>.Failure("Güvenlik politikası gereği yalnızca SELECT sorgularına izin verilir.");
        }

        // Metin sabitlerini ('...') soyutla ki Türkçe aramalarda yanlış pozitif çıkmasın
        string structuralSql = StripSingleQuotedLiterals(sql);

        Match forbiddenMatch = ForbiddenKeywordsRegex().Match(structuralSql);
        if (forbiddenMatch.Success)
        {
            return Result<string>.Failure(
                $"Yasaklı SQL anahtar kelimesi veya sistem fonksiyonu tespit edildi: '{forbiddenMatch.Value}'.");
        }

        // EXTRACT(... FROM ...) ve TRIM(... FROM ...) ifadelerini tablo kontrolünden ayıkla
        string sqlForTableCheck = ExtractOrTrimFromRegex().Replace(structuralSql, " ");

        // Virgüllü örtük JOIN (FROM transactions, query_logs) engeli
        if (CommaJoinAfterFromRegex().IsMatch(sqlForTableCheck))
        {
            return Result<string>.Failure("Virgüllü çoklu tablo sorgularına izin verilmez.");
        }

        MatchCollection tableMatches = TableReferenceRegex().Matches(sqlForTableCheck);
        if (tableMatches.Count == 0)
        {
            return Result<string>.Failure("Sorgu mutlaka izin verilen 'transactions' tablosunu hedeflemelidir.");
        }

        foreach (Match match in tableMatches)
        {
            string tableName = match.Groups[1].Value.Replace("\"", string.Empty).Trim();
            if (!AllowedTables.Contains(tableName))
            {
                return Result<string>.Failure(
                    $"Yetkisiz tablo erişimi engellendi: '{tableName}'. Yalnızca 'transactions' sorgulanabilir.");
            }
        }

        // LIMIT kontrolü ve otomatik koruma
        Match limitMatch = LimitClauseRegex().Match(structuralSql);
        if (limitMatch.Success)
        {
            if (!int.TryParse(limitMatch.Groups[1].Value, out int requestedLimit) ||
                requestedLimit <= 0 ||
                requestedLimit > MaxAllowedLimit)
            {
                return Result<string>.Failure(
                    $"LIMIT değeri 1 ile {MaxAllowedLimit} arasında olmalıdır.");
            }
        }
        else
        {
            sql = $"{sql} LIMIT {MaxAllowedLimit}";
        }

        return Result<string>.Success(sql);
    }

    private static string StripMarkdownCodeFences(string input)
    {
        string trimmed = input.Trim();
        if (!trimmed.StartsWith("```", StringComparison.Ordinal))
        {
            return trimmed;
        }

        int firstNewLine = trimmed.IndexOf('\n');
        if (firstNewLine < 0)
        {
            return trimmed.Trim('`');
        }

        string withoutOpening = trimmed[(firstNewLine + 1)..];
        int closingFence = withoutOpening.LastIndexOf("```", StringComparison.Ordinal);
        return closingFence >= 0 ? withoutOpening[..closingFence] : withoutOpening;
    }

    private static string StripSingleQuotedLiterals(string sql) =>
        SingleQuotedLiteralRegex().Replace(sql, "''");

    [GeneratedRegex(@"^SELECT\s", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex StartsWithSelectRegex();

    [GeneratedRegex(@"'(?:''|[^'])*'", RegexOptions.CultureInvariant)]
    private static partial Regex SingleQuotedLiteralRegex();

    [GeneratedRegex(
        @"\b(INSERT|UPDATE|DELETE|DROP|ALTER|TRUNCATE|CREATE|GRANT|REVOKE|COPY|EXEC|EXECUTE|CALL|MERGE|VACUUM|DO|SET|PREPARE|EXPLAIN|INTO|LOCK|PG_SLEEP|PG_READ_FILE|PG_LS_DIR|PG_STAT_FILE|PG_CATALOG|INFORMATION_SCHEMA|PG_SHADOW|PG_ROLES|PG_USER|PG_AUTHID|DBLINK|LO_IMPORT|LO_EXPORT|SET_CONFIG|CURRENT_SETTING|VERSION)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ForbiddenKeywordsRegex();

    [GeneratedRegex(@"\b(?:EXTRACT|TRIM)\s*\([^()]*\)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ExtractOrTrimFromRegex();

    [GeneratedRegex(@"\bFROM\s+[a-zA-Z_""][a-zA-Z0-9_.""]*(?:\s+(?:AS\s+)?[a-zA-Z_][a-zA-Z0-9_]*)?\s*,", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CommaJoinAfterFromRegex();

    [GeneratedRegex(@"\b(?:FROM|JOIN)\s+([a-zA-Z_""][a-zA-Z0-9_.""]*)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TableReferenceRegex();

    [GeneratedRegex(@"\bLIMIT\s+(\d+)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LimitClauseRegex();
}