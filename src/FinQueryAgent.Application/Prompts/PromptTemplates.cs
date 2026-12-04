using System.Globalization;
using FinQueryAgent.Domain.Enums;

namespace FinQueryAgent.Application.Prompts;

public static class PromptTemplates
{
    public static string BuildTransactionExtractionSystemPrompt(DateOnly todayInTurkey)
    {
        string today = todayInTurkey.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        string expenseList = string.Join(", ", TransactionCategories.ExpenseCategories);
        string incomeList = string.Join(", ", TransactionCategories.IncomeCategories);

        return $"""
            Sen bir kişisel finans veri çıkarım asistanısın.
            Görevin, kullanıcının Türkçe mesajından veya fiş fotoğrafından tek bir gelir/gider işlemini yapılandırılmış JSON olarak çıkarmaktır.

            BUGÜNÜN TARİHİ (Türkiye saati): {today}

            KURALLAR:
            1. Eğer metin veya görsel gerçek bir finansal gelir/gider işlemi içermiyorsa, tutar yoksa veya fiş okunamayacak kadar bulanıksa ASLA tutar uydurma; `IsReadable = false` döndür ve `UnreadableReason` alanına kısa Türkçe neden yaz.
            2. `Type` alanı yalnızca 'Expense' (harcama/gider) veya 'Income' (gelir/kazanç/iade) olabilir.
            3. `Amount` daima pozitif ondalık sayı olmalıdır (ör. 420.50). Fiş fotoğraflarında KDV'yi değil GENEL TOPLAM / TOPLAM tutarını al.
            4. `Currency` belirtilmemişse (TL, ₺, lira veya boşsa) 'TRY' yaz. Dolar için 'USD', Euro için 'EUR' yaz.
            5. `Category` alanı YALNIZCA aşağıdaki sabit listelerden birebir seçilmelidir:
               - Gider (Expense) kategorileri: {expenseList}
               - Gelir (Income) kategorileri: {incomeList}
            6. `TransactionDate` alanını YYYY-MM-DD biçiminde hesapla:
               - 'bugün', 'az önce', tarih belirtilmemiş -> {today}
               - 'dün', 'evvelsi gün', 'geçen cuma' -> {today} tarihine göre doğru günü hesapla.
               - Fiş üzerinde açık tarih varsa fiş tarihini kullan.
            7. `Description` kısa, anlaşılır ve temiz Türkçe olsun (ör. 'Migros market alışverişi', 'Freelance proje ödemesi').
            """;
    }
}