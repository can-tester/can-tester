using CanReaderFD.Core.Model;

namespace CanReaderFD.App.ViewModels;

/// <summary>Wiersz do podgladu na zywo (sformatowany).</summary>
public sealed class FrameRow
{
    public int Number { get; init; }
    public string Time { get; init; } = "";
    public string Id { get; init; } = "";
    public string Type { get; init; } = "";
    public string Dir { get; init; } = "";
    public int Len { get; init; }
    public string Data { get; init; } = "";

    public static FrameRow From(int number, CanFrame f) => new()
    {
        Number = number,
        Time = f.Timestamp.TotalMilliseconds.ToString("F1", System.Globalization.CultureInfo.InvariantCulture),
        Id = f.IsExtended ? f.Id.ToString("X8") : f.Id.ToString("X3"),
        Type = f.IsErrorFrame ? "ER" : f.IsRemote ? "RR" : f.IsFd ? (f.BitrateSwitch ? "FB" : "FD") : "DT",
        Dir = f.Direction == CanDirection.Rx ? "Rx" : "Tx",
        Len = f.Length,
        Data = f.IsRemote ? "" : string.Join(' ', f.Data.Select(b => b.ToString("X2"))),
    };
}
