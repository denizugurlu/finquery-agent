using FinQueryAgent.Application.Security;
using FinQueryAgent.Domain.Common;

namespace FinQueryAgent.UnitTests.Security;

public sealed class SqlSafetyValidatorTests
{
    private readonly SqlSafetyValidator _validator = new();

    [Fact]
    public void ValidateAndSanitize_ValidAggregateQuery_SucceedsAndAddsLimit()
    {
        const string sql = """
            SELECT category, SUM(amount) AS total_spent
            FROM transactions
            WHERE type = 'Expense' AND category = 'Yeme-İçme'
            GROUP BY category
            ORDER BY total_spent DESC;
            """;

        Result<string> result = _validator.ValidateAndSanitize(sql);

        Assert.True(result.IsSuccess);
        Assert.EndsWith("LIMIT 100", result.Value, StringComparison.Ordinal);
        Assert.DoesNotContain(";", result.Value);
    }

    [Fact]
    public void ValidateAndSanitize_ValidQueryWithExtractFrom_Succeeds()
    {
        const string sql = """
            SELECT EXTRACT(MONTH FROM transaction_date) AS ay, SUM(amount) AS toplam
            FROM transactions
            WHERE type = 'Expense'
            GROUP BY ay
            LIMIT 12
            """;

        Result<string> result = _validator.ValidateAndSanitize(sql);

        Assert.True(result.IsSuccess);
        Assert.Equal(sql.Trim(), result.Value);
    }

    [Fact]
    public void ValidateAndSanitize_MarkdownWrappedSql_StripsCodeFenceAndSucceeds()
    {
        const string sql = """
            ```sql
            SELECT COUNT(*) FROM transactions WHERE description ILIKE '%set%'
            ```
            """;

        Result<string> result = _validator.ValidateAndSanitize(sql);

        Assert.True(result.IsSuccess);
        Assert.StartsWith("SELECT COUNT(*)", result.Value, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("DROP TABLE transactions")]
    [InlineData("DELETE FROM transactions WHERE id = 1")]
    [InlineData("UPDATE transactions SET amount = 1 WHERE id = 1")]
    [InlineData("INSERT INTO transactions (amount) VALUES (10)")]
    [InlineData("SELECT * FROM transactions; DROP TABLE transactions;")]
    [InlineData("WITH d AS (DELETE FROM transactions RETURNING *) SELECT * FROM d")]
    [InlineData("SELECT * FROM transactions -- yorum enjeksiyonu")]
    [InlineData("SELECT * FROM transactions /* blok yorum */")]
    [InlineData("SELECT pg_sleep(10) FROM transactions")]
    [InlineData("SELECT set_config('app.current_user_id', '222', true), * FROM transactions")]
    [InlineData("SELECT current_setting('app.current_user_id') FROM transactions")]
    [InlineData("SELECT * FROM query_logs")]
    [InlineData("SELECT * FROM pending_transactions")]
    [InlineData("SELECT * FROM information_schema.tables")]
    [InlineData("SELECT * FROM pg_roles")]
    [InlineData("SELECT * FROM transactions, query_logs")]
    [InlineData("SELECT * FROM transactions JOIN query_logs ON true")]
    [InlineData("SELECT * FROM transactions LIMIT 500")]
    [InlineData("SELECT 1")]
    public void ValidateAndSanitize_MaliciousOrUnauthorizedSql_Fails(string dangerousSql)
    {
        Result<string> result = _validator.ValidateAndSanitize(dangerousSql);

        Assert.True(result.IsFailure, $"Tehlikeli sorgu engellenmedi: {dangerousSql}");
    }
}