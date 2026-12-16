using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Text;

namespace larpSync.Core.Acre;

/// <summary>
/// Talks to the ACRE2 TeamSpeak plugin over its two named pipes, the same way Arma's ACRE extension does.
/// Only one program at a time can hold these pipes, so this fails while Arma with ACRE runs on the same PC.
/// Messages look like "name:param1,param2," in both directions.
/// </summary>
internal sealed class AcrePipe : IDisposable
{
    private const string FromTs = "acre_comm_pipe_fromTS";   // the plugin writes, we read
    private const string ToTs = "acre_comm_pipe_toTS";       // we write, the plugin reads

    private NamedPipeClientStream? _read;
    private NamedPipeClientStream? _write;
    private readonly BlockingCollection<string> _outbox = new();
    private CancellationTokenSource? _cts;

    /// <summary>A message from the plugin: procedure name and its parameters.</summary>
    public event Action<string, string[]>? Message;
    /// <summary>The pipe broke (TeamSpeak closed, plugin reloaded...).</summary>
    public event Action<Exception?>? Disconnected;

    public bool Connected => _read?.IsConnected == true && _write?.IsConnected == true;

    /// <summary>Opens both pipes. Throws <see cref="TimeoutException"/> if TeamSpeak/ACRE isn't there.</summary>
    public void Connect()
    {
        Close();
        var read = new NamedPipeClientStream(".", FromTs, PipeDirection.InOut);
        var write = new NamedPipeClientStream(".", ToTs, PipeDirection.InOut);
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
        var ct = _cts.Token;
        new Thread(() => ReadLoop(read, ct)) { IsBackground = true, Name = "ACRE pipe read" }.Start();
        new Thread(() => WriteLoop(write, ct)) { IsBackground = true, Name = "ACRE pipe write" }.Start();
    }

    /// <summary>Queues "name:params" for the plugin. Parameters are joined with commas plus a trailing comma.</summary>
    public void Send(string name, params object[] args)
    {
        var sb = new StringBuilder(name).Append(':');
        foreach (var a in args) sb.Append(Format(a)).Append(',');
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
        var buf = new byte[8192];
        var msg = new MemoryStream();
        Exception? error = null;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                int n = pipe.Read(buf, 0, buf.Length);
                if (n == 0) break;
                msg.Write(buf, 0, n);
                if (OperatingSystem.IsWindows() && !pipe.IsMessageComplete) continue;
                var text = Encoding.ASCII.GetString(msg.GetBuffer(), 0, (int)msg.Length).TrimEnd('\0');
                msg.SetLength(0);
                // a message may hold several NUL-separated messages if the plugin wrote fast
                foreach (var one in text.Split('\0', StringSplitOptions.RemoveEmptyEntries))
                {
                    int colon = one.IndexOf(':');
                    if (colon < 1) continue;
                    var p = one[(colon + 1)..].Split(',');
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
            foreach (var m in _outbox.GetConsumingEnumerable(ct))
            {
                var bytes = Encoding.ASCII.GetBytes(m);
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
        _read?.Dispose(); _read = null;
        _write?.Dispose(); _write = null;
    }

    public void Dispose() => Close();
}
