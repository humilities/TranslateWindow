using System.Collections.Concurrent;

namespace TranslateWindow.Services;

public sealed class TranslationCache
{
    private const int MaxEntries = 4000;
    private readonly ConcurrentDictionary<string, string> _cache = new(StringComparer.Ordinal);

    public bool TryGet(string targetLang, string sourceText, out string translated)
    {
        return _cache.TryGetValue(MakeKey(targetLang, sourceText), out translated!);
    }

    public void Set(string targetLang, string sourceText, string translated)
    {
        if (string.IsNullOrWhiteSpace(sourceText) || string.IsNullOrWhiteSpace(translated))
            return;

        if (_cache.Count >= MaxEntries)
        {
            // Lightweight eviction: clear half when cap is reached
            int toRemove = MaxEntries / 2;
            foreach (string key in _cache.Keys)
            {
                if (toRemove-- <= 0) break;
                _cache.TryRemove(key, out _);
            }
        }

        _cache[MakeKey(targetLang, sourceText)] = translated;
    }

    public void Clear() => _cache.Clear();

    public int Count => _cache.Count;

    private static string MakeKey(string targetLang, string sourceText) =>
        $"{targetLang.ToLowerInvariant()}|{sourceText.Trim()}";
}
