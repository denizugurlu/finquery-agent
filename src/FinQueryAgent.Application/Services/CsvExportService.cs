using System.Globalization;
using System.Text;
using FinQueryAgent.Domain.Entities;

namespace FinQueryAgent.Application.Services;

public sealed class CsvExportService
{
    private static readonly UTF8Encoding Utf8WithBom = new(encoderShouldEmitUTF8Identifier: true);
    private static readonly char[] FormulaTriggerChars = ['=', '+', '-', '@', '\t', '\r'];

    public byte[] ExportTransactions(IReadOnlyList<Transaction> transactions)
    {
        using MemoryStream memoryStream = new();
        using (StreamWriter writer = new(memoryStream, Utf8WithBom, leaveOpen: true))
        {
            writer.WriteLine("Id,Tarih,Tip,Tutar,ParaBirimi,Kategori,Aciklama,Kaynak,OlusturulmaUtc");

            foreach (Transaction tx in transactions)
            {
                string line = string.Join(
                    ',',
                    tx.Id.ToString(CultureInfo.InvariantCulture),
                    tx.TransactionDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    EscapeCsvField(tx.Type.ToString()),
                    tx.Amount.ToString("F2", CultureInfo.InvariantCulture),
                    EscapeCsvField(tx.Currency),
                    EscapeCsvField(tx.Category),
                    EscapeCsvField(tx.Description),
                    EscapeCsvField(tx.SourceType.ToString()),
                    tx.CreatedAt.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));

                writer.WriteLine(line);
            }
        }

        return memoryStream.ToArray();
    }

    private static string EscapeCsvField(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        string safeValue = value;

        // OWASP CSV Formula Injection koruması (=, +, -, @ ile başlayan hücreleri etkisizleştir)
        if (FormulaTriggerChars.Contains(safeValue[0]))
        {
            safeValue = "'" + safeValue;
        }

        bool needsQuotes = safeValue.Contains(',')
            || safeValue.Contains('"')
            || safeValue.Contains('\n')
            || safeValue.Contains('\r');

        if (!needsQuotes)
        {
            return safeValue;
        }

        return $"\"{safeValue.Replace("\"", "\"\"")}\"";
    }
}
