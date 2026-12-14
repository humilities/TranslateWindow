using TranslateWindow.Models;

namespace TranslateWindow.Services;

public sealed class TranslationHistoryService
{
    private const int MaxEntries = 30;
    private readonly object _lock = new();
    private readonly LinkedList<TranslationHistoryEntry> _entries = new();

    public event Action? HistoryUpdated;

    public void Add(TranslationHistoryEntry entry)
    {
        lock (_lock)
        {
            _entries.AddFirst(entry);
            while (_entries.Count > MaxEntries)
                _entries.RemoveLast();
        }
        HistoryUpdated?.Invoke();
    }

    public IReadOnlyList<TranslationHistoryEntry> GetAll()
    {
        lock (_lock)
        {
            return _entries.ToList();
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            _entries.Clear();
        }
        HistoryUpdated?.Invoke();
    }
}
