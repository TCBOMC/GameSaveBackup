using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;

namespace GameSaveBackup.Services;

public sealed class IpcClient : IDisposable
{
    private readonly object _sync = new object();
    private NamedPipeClientStream _pipe;
    private StreamReader _reader;
    private StreamWriter _writer;

    public bool IsConnected
    {
        get { lock (_sync) return _pipe != null && _pipe.IsConnected; }
    }

    public void Connect(int timeoutMs)
    {
        lock (_sync)
        {
            DisposeCore();
            _pipe = new NamedPipeClientStream(".", IpcProtocol.PipeName, PipeDirection.InOut, PipeOptions.None);
            _pipe.Connect(timeoutMs);
            _reader = new StreamReader(_pipe, Encoding.UTF8, false, 1024, true);
            _writer = new StreamWriter(_pipe, new UTF8Encoding(false), 1024, true) { AutoFlush = true };
        }
    }

    public IpcProtocol.Response Send(IpcProtocol.Request request)
    {
        lock (_sync)
        {
            if (_pipe == null || !_pipe.IsConnected) throw new InvalidOperationException("尚未连接到备份后端。");
            string payload = JsonSerializer.Serialize(request, IpcProtocol.Options);
            _writer.WriteLine(payload);
            string line = _reader.ReadLine();
            if (string.IsNullOrWhiteSpace(line)) return new IpcProtocol.Response { Ok = false, Error = "后端未返回响应。" };
            return JsonSerializer.Deserialize<IpcProtocol.Response>(line, IpcProtocol.Options) ?? new IpcProtocol.Response { Ok = false, Error = "后端响应无效。" };
        }
    }

    public void Dispose()
    {
        lock (_sync) DisposeCore();
    }

    private void DisposeCore()
    {
        try { _writer?.Dispose(); } catch { }
        try { _reader?.Dispose(); } catch { }
        try { _pipe?.Dispose(); } catch { }
        _writer = null;
        _reader = null;
        _pipe = null;
    }
}
