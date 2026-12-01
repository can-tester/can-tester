using CanReaderFD.App.Mvvm;
using CanReaderFD.Core.Model;

namespace CanReaderFD.App.ViewModels;

/// <summary>Wiersz widoku Monitor: jeden na ID, aktualizowany na zywo.</summary>
public sealed class MonitorRow : ViewModelBase
{
    /// <summary>Klucz identyczny jak w indeksie Monitora i w filtrze ID.</summary>
    public ulong Key { get; }
    public string Id { get; }
    public bool IsExtended { get; }

    private string _type = "";
    private string _dir = "";
    private int _len;
    private string _data = "";
    private int _count;
    private string _period = "";

    public MonitorRow(ulong key, string id, bool isExtended) { Key = key; Id = id; IsExtended = isExtended; }

    public string Type { get => _type; set => Set(ref _type, value); }
    public string Dir { get => _dir; set => Set(ref _dir, value); }
    public int Len { get => _len; set => Set(ref _len, value); }
    public string Data { get => _data; set => Set(ref _data, value); }
    public int Count { get => _count; set => Set(ref _count, value); }
    public string Period { get => _period; set => Set(ref _period, value); }

    private TimeSpan _lastTs;

    public void Update(CanFrame f)
    {
        if (_count > 0)
        {
            double ms = (f.Timestamp - _lastTs).TotalMilliseconds;
            Period = ms >= 0 && ms < 100_000 ? ms.ToString("F1") : "";
        }
        _lastTs = f.Timestamp;
        Type = f.IsErrorFrame ? "ERR" : f.IsRemote ? "RTR" : f.IsFd ? "FD" : "CAN";
        Dir = f.Direction == CanDirection.Rx ? "Rx" : "Tx";
        Len = f.Length;
        Data = f.IsRemote ? "" : string.Join(' ', f.Data.Select(b => b.ToString("X2")));
        Count++;
    }
}
