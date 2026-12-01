using CanReaderFD.App.Mvvm;

namespace CanReaderFD.App.ViewModels;

/// <summary>
/// Wiersz bocznego panelu filtra ID: jeden na uslyszane ID, z checkboxem.
/// Zaznaczone (Enabled=true) = ID widoczne w Monitorze/Trace i zapisywane; odznaczone = pomijane.
/// Lista uzupelnia sie na zywo w miare pojawiania sie nowych ID.
/// </summary>
public sealed class IdFilterRow : ViewModelBase
{
    private readonly Action<IdFilterRow>? _onToggle;

    /// <summary>Klucz identyczny jak w indeksie Monitora: (ext ? 1 : 0) &lt;&lt; 32 | id.</summary>
    public ulong Key { get; }
    public string Id { get; }
    public bool IsExtended { get; }

    public IdFilterRow(ulong key, string id, bool isExtended, Action<IdFilterRow>? onToggle)
    {
        Key = key;
        Id = id;
        IsExtended = isExtended;
        _onToggle = onToggle;
    }

    private bool _enabled = true;   // domyslnie wszystkie zaznaczone
    public bool Enabled
    {
        get => _enabled;
        set { if (Set(ref _enabled, value)) _onToggle?.Invoke(this); }
    }

    private int _count;
    public int Count { get => _count; set => Set(ref _count, value); }
}
