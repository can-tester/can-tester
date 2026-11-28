using CanReaderFD.Core.Model;

namespace CanReaderFD.Core.Io;

/// <summary>Zapis strumienia ramek do pliku sladu (trace).</summary>
public interface ITraceWriter : IDisposable
{
    void Write(CanFrame frame);
    int Count { get; }
}
