using System.ComponentModel.DataAnnotations;

namespace FinQueryAgent.Infrastructure.AI;

public sealed class AiOptions : IValidatableObject
{
    public const string SectionName = "Ai";
    public const string GeminiProvider = "Gemini";
    public const string OllamaProvider = "Ollama";

    [Required(ErrorMessage = "Ai:Provider ayarı zorunludur ('Gemini' veya 'Ollama').")]
    public string Provider { get; init; } = GeminiProvider;

    [Required(ErrorMessage = "Ai:ModelId ayarı zorunludur (ör. 'gemini-2.5-flash').")]
    public string ModelId { get; init; } = "gemini-2.5-flash";

    public string? GeminiApiKey { get; init; }

    public string OllamaEndpoint { get; init; } = "http://localhost:11434";

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (string.Equals(Provider, GeminiProvider, StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(GeminiApiKey) ||
                GeminiApiKey.Contains("your_gemini_api_key", StringComparison.OrdinalIgnoreCase))
            {
                yield return new ValidationResult(
                    "Ai:Provider='Gemini' iken geçerli bir Ai:GeminiApiKey girilmelidir (.env dosyasını kontrol et).",
                    [nameof(GeminiApiKey)]);
            }
        }
        else if (string.Equals(Provider, OllamaProvider, StringComparison.OrdinalIgnoreCase))
        {
            if (!Uri.TryCreate(OllamaEndpoint, UriKind.Absolute, out Uri? uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                yield return new ValidationResult(
                    "Ai:Provider='Ollama' iken geçerli bir HTTP/HTTPS Ai:OllamaEndpoint adresi girilmelidir.",
                    [nameof(OllamaEndpoint)]);
            }
        }
        else
        {
            yield return new ValidationResult(
                $"Desteklenmeyen Ai:Provider değeri: '{Provider}'. Yalnızca '{GeminiProvider}' veya '{OllamaProvider}' kullanılabilir.",
                [nameof(Provider)]);
        }
    }
}