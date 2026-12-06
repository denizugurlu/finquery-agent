using System.ComponentModel;

namespace FinQueryAgent.Application.Contracts;

public sealed class ExtractedTransactionBatchDto
{
    [Description("Metin, fiş fotoğrafı veya sesli mesajdan en az bir geçerli gelir/gider çıkarılabildiyse true, aksi hâlde false.")]
    public bool IsReadable { get; init; }

    [Description("IsReadable false ise neden okunamadığının kısa Türkçe açıklaması; true ise null.")]
    public string? UnreadableReason { get; init; }

    [Description("Çıkarılan bir veya daha fazla gelir/gider işlemi listesi (tek mesajda en fazla 10 işlem).")]
    public List<ExtractedTransactionItemDto> Transactions { get; init; } = [];
}

public sealed class ExtractedTransactionItemDto
{
    [Description("İşlem tipi: Sadece 'Income' (gelir) veya 'Expense' (gider).")]
    public string Type { get; init; } = "Expense";

    [Description("Pozitif sayısal tutar (ör. 420.50). Binlik ayırıcı kullanma.")]
    public decimal Amount { get; init; }

    [Description("Para birimi kodu: Sadece 'TRY', 'USD' veya 'EUR'. Belirtilmemişse 'TRY'.")]
    public string Currency { get; init; } = "TRY";

    [Description("Sistem prompt'unda verilen sabit kategorilerden tam eşleşen tek kategori adı.")]
    public string Category { get; init; } = string.Empty;

    [Description("İşlemi özetleyen kısa ve temiz Türkçe açıklama (en fazla 100 karakter, ör. 'Migros haftalık alışveriş').")]
    public string Description { get; init; } = string.Empty;

    [Description("İşlem tarihi YYYY-MM-DD biçiminde (ör. '2026-12-07'). Belirtilmemişse bugünün tarihi.")]
    public string TransactionDate { get; init; } = string.Empty;
}
