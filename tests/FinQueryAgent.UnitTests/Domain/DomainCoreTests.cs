using FinQueryAgent.Domain.Common;
using FinQueryAgent.Domain.Entities;
using FinQueryAgent.Domain.Enums;

namespace FinQueryAgent.UnitTests.Domain;

public sealed class DomainCoreTests
{
    [Fact]
    public void Result_Failure_AccessingValue_ThrowsInvalidOperationException()
    {
        Result<int> result = Result<int>.Failure("Bir hata oluştu.");

        Assert.True(result.IsFailure);
        Assert.False(result.IsSuccess);
        Assert.Equal("Bir hata oluştu.", result.Error);
        Assert.Throws<InvalidOperationException>(() => _ = result.Value);
    }

    [Theory]
    [InlineData("market", TransactionType.Expense, "Market")]
    [InlineData("yeme-içme", TransactionType.Expense, "Yeme-İçme")]
    [InlineData("  YEME-İÇME  ", TransactionType.Expense, "Yeme-İçme")]
    [InlineData("iade", TransactionType.Income, "İade")]
    [InlineData("İADE", TransactionType.Income, "İade")]
    public void TransactionCategories_TryNormalize_HandlesTurkishCasing(
        string input,
        TransactionType type,
        string expected)
    {
        bool matched = TransactionCategories.TryNormalize(input, type, out string normalized);

        Assert.True(matched);
        Assert.Equal(expected, normalized);
    }

    [Fact]
    public void TransactionCategories_TryNormalize_RejectsIncomeCategoryForExpense()
    {
        bool matched = TransactionCategories.TryNormalize("Maaş", TransactionType.Expense, out _);

        Assert.False(matched);
    }

    [Fact]
    public void Transaction_Create_WithValidData_NormalizesAndSucceeds()
    {
        Result<Transaction> result = Transaction.Create(
            telegramUserId: 123456,
            type: TransactionType.Expense,
            amount: 420.556m,
            currency: "try",
            category: "yeme-içme",
            description: "  Akşam yemeği  ",
            transactionDate: new DateOnly(2026, 12, 3),
            sourceType: TransactionSource.Text);

        Assert.True(result.IsSuccess);
        Assert.Equal(420.56m, result.Value.Amount);
        Assert.Equal("TRY", result.Value.Currency);
        Assert.Equal("Yeme-İçme", result.Value.Category);
        Assert.Equal("Akşam yemeği", result.Value.Description);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-50)]
    public void Transaction_Create_WithNonPositiveAmount_Fails(decimal invalidAmount)
    {
        Result<Transaction> result = Transaction.Create(
            telegramUserId: 123456,
            type: TransactionType.Expense,
            amount: invalidAmount,
            currency: "TRY",
            category: "Market",
            description: "Test",
            transactionDate: new DateOnly(2026, 12, 3),
            sourceType: TransactionSource.Text);

        Assert.True(result.IsFailure);
    }

    [Fact]
    public void Transaction_Create_WithUnsupportedCurrency_Fails()
    {
        Result<Transaction> result = Transaction.Create(
            telegramUserId: 123456,
            type: TransactionType.Expense,
            amount: 100m,
            currency: "GBP",
            category: "Market",
            description: "Test",
            transactionDate: new DateOnly(2026, 12, 3),
            sourceType: TransactionSource.Text);

        Assert.True(result.IsFailure);
    }
}