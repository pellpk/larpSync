using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Text;

namespace larpSync.Core.Acre;

// talks to the acre plugin in teamspeak, only one program can do it at a time
internal sealed class AcrePipe : IDisposable
{
    private const string FromTs = "acre_comm_pipe_fromTS"; // we read from this
    private const string ToTs = "acre_comm_pipe_toTS"; // we write to this

    private NamedPipeClientStream? _read;
    private NamedPipeClientStream? _write;
    private readonly BlockingCollection<string> _outbox = new();
    private CancellationTokenSource? _cts;

    public event Action<string, string[]>? Message;
    public event Action<Exception?>? Disconnected;

    public bool Connected => _read?.IsConnected == true && _write?.IsConnected == true;

    // throws if teamspeak isnt open
    public void Connect()
    {
        Close();
        NamedPipeClientStream read = new NamedPipeClientStream(".", FromTs, PipeDirection.InOut);
        NamedPipeClientStream write = new NamedPipeClientStream(".", ToTs, PipeDirection.InOut);
        try
        {
            read.Connect(1500);
            write.Connect(1500);
            if (OperatingSystem.IsWindows())
            {
                read.ReadMode = PipeTransmissionMode.Message;
                write.ReadMode = PipeTransmissionMode.Message;
            }
        }
        catch
        {
            read.Dispose();
            write.Dispose();
            throw;
        }
        _read = read;
        _write = write;
        _cts = new CancellationTokenSource();
        CancellationToken ct = _cts.Token;
        new Thread(() => ReadLoop(read, ct)) { IsBackground = true, Name = "ACRE pipe read" }.Start();
        new Thread(() => WriteLoop(write, ct)) { IsBackground = true, Name = "ACRE pipe write" }.Start();
    }

    // send a message to the plugin
    public void Send(string name, params object[] args)
    {
        StringBuilder sb = new StringBuilder(name).Append(':');
        foreach (object a in args) sb.Append(Format(a)).Append(',');
        if (args.Length == 0) sb.Append(',');
        _outbox.Add(sb.ToString());
    }

    private static string Format(object a) => a switch
    {
        bool b => b ? "1" : "0",
        double d => d.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture),
        float f => f.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture),
        _ => Convert.ToString(a, System.Globalization.CultureInfo.InvariantCulture) ?? "",
    };

    private void ReadLoop(NamedPipeClientStream pipe, CancellationToken ct)
    {
        byte[] buf = new byte[8192];
        MemoryStream msg = new MemoryStream();
        Exception? error = null;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                int n = pipe.Read(buf, 0, buf.Length);
                if (n == 0) break;
                msg.Write(buf, 0, n);
                if (OperatingSystem.IsWindows() && !pipe.IsMessageComplete) continue;
                string text = Encoding.ASCII.GetString(msg.GetBuffer(), 0, (int)msg.Length).TrimEnd('\0');
                msg.SetLength(0);
                // could be a few messages at once, so split them
                foreach (string one in text.Split('\0', StringSplitOptions.RemoveEmptyEntries))
                {
                    int colon = one.IndexOf(':');
                    if (colon < 1) continue;
                    string[] p = one[(colon + 1)..].Split(',');
                    if (p.Length > 0 && p[^1] == "") p = p[..^1];
                    Message?.Invoke(one[..colon], p);
                }
            }
        }
        catch (Exception e) when (!ct.IsCancellationRequested) { error = e; }
        catch { }
        if (!ct.IsCancellationRequested) Disconnected?.Invoke(error);
    }

    private void WriteLoop(NamedPipeClientStream pipe, CancellationToken ct)
    {
        try
        {
            foreach (string m in _outbox.GetConsumingEnumerable(ct))
            {
                byte[] bytes = Encoding.ASCII.GetBytes(m);
                pipe.Write(bytes, 0, bytes.Length);
                pipe.Flush();
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { if (!ct.IsCancellationRequested) Disconnected?.Invoke(e); }
    }

    public void Close()
    {
        _cts?.Cancel();
        _cts = null;
        while (_outbox.TryTake(out _)) { }
        _read?.Dispose();
        _read = null;
        _write?.Dispose();
        _write = null;
    }

    public void Dispose() => Close();
}
