using System.Globalization;

namespace FinQueryAgent.Domain.Enums;

public static class TransactionCategories
{
    private static readonly CultureInfo TurkishCulture = CultureInfo.GetCultureInfo("tr-TR");

    public static IReadOnlyList<string> ExpenseCategories { get; } =
    [
        "Market",
        "Yeme-İçme",
        "Ulaşım",
        "Kira",
        "Fatura",
        "Sağlık",
        "Giyim",
        "Eğlence",
        "Eğitim",
        "Teknoloji",
        "Diğer Gider"
    ];

    public static IReadOnlyList<string> IncomeCategories { get; } =
    [
        "Maaş",
        "Freelance",
        "Burs/Harçlık",
        "Yatırım",
        "İade",
        "Diğer Gelir"
    ];

    public static IReadOnlyList<string> All { get; } =
        [.. ExpenseCategories, .. IncomeCategories];

    public static IReadOnlyList<string> GetForType(TransactionType type) =>
        type == TransactionType.Income ? IncomeCategories : ExpenseCategories;

    public static bool TryNormalize(
        string? rawCategory,
        TransactionType type,
        out string normalizedCategory)
    {
        normalizedCategory = string.Empty;

        if (string.IsNullOrWhiteSpace(rawCategory))
        {
            return false;
        }

        string trimmed = rawCategory.Trim();
        IReadOnlyList<string> allowed = GetForType(type);

        foreach (string candidate in allowed)
        {
            if (string.Equals(candidate, trimmed, StringComparison.Ordinal) ||
                TurkishCulture.CompareInfo.Compare(candidate, trimmed, CompareOptions.IgnoreCase) == 0)
            {
                normalizedCategory = candidate;
                return true;
            }
        }

        return false;
    }

    public static string GetFallback(TransactionType type) =>
        type == TransactionType.Income ? "Diğer Gelir" : "Diğer Gider";
}