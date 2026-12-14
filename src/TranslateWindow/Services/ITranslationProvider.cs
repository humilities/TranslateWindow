using TranslateWindow.Models;

namespace TranslateWindow.Services;

public interface ITranslationProvider
{
    string Name { get; }

    Task<Dictionary<int, string>> TranslateBatchAsync(
        IReadOnlyDictionary<int, string> indexedTexts,
        string targetLanguage,
        string contextWindowTitle,
        AppSettings settings,
        CancellationToken ct);
}
