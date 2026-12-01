using System;
using System.Collections.Concurrent;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace GameSaveBackup.Services;

internal sealed class IpcServer : IDisposable
{
    private readonly Func<IpcProtocol.Request, Task<IpcProtocol.Response>> _handler;
    private readonly ConcurrentDictionary<NamedPipeServerStream, byte> _clients = new ConcurrentDictionary<NamedPipeServerStream, byte>();
    private CancellationTokenSource _cts;
    private Task _listener;
    private bool _stopped;

    public IpcServer(Func<IpcProtocol.Request, Task<IpcProtocol.Response>> handler)
    {
        _handler = handler;
    }

    public void Start()
    {
        _cts = new CancellationTokenSource();
        _listener = Task.Run(() => ListenAsync(_cts.Token));
        AppLogger.Write("后端 IPC 服务已启动: " + IpcProtocol.PipeName);
    }

    public void Stop()
    {
        if (_stopped) return;
        _stopped = true;
        _cts?.Cancel();
        foreach (NamedPipeServerStream client in _clients.Keys)
        {
            try { client.Close(); } catch { }
        }
        _clients.Clear();
        _listener?.Wait(TimeSpan.FromSeconds(2));
        _cts?.Dispose();
        _cts = null;
        _listener = null;
    }

    private async Task ListenAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            NamedPipeServerStream server = new NamedPipeServerStream(IpcProtocol.PipeName, PipeDirection.InOut, 8, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            try
            {
                await server.WaitForConnectionAsync(token);
            }
            catch (OperationCanceledException)
            {
                server.Dispose();
                return;
            }
            catch (Exception ex)
            {
                AppLogger.Write("IPC 等待连接失败: " + ex.Message);
                server.Dispose();
                continue;
            }
            _clients.TryAdd(server, 0);
            _ = HandleClientAsync(server);
        }
    }

    private async Task HandleClientAsync(NamedPipeServerStream server)
    {
        try
        {
            using (server)
            {
                using StreamReader reader = new StreamReader(server, Encoding.UTF8, false, 1024, true);
                using StreamWriter writer = new StreamWriter(server, new UTF8Encoding(false), 1024, true) { AutoFlush = true };
                while (!_stopped)
                {
                    string line = await reader.ReadLineAsync();
                    if (line == null) break;
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    IpcProtocol.Request request = JsonSerializer.Deserialize<IpcProtocol.Request>(line, IpcProtocol.Options);
                    if (request == null) continue;
                    IpcProtocol.Response response = await _handler(request);
                    string payload = JsonSerializer.Serialize(response, IpcProtocol.Options);
                    await writer.WriteLineAsync(payload);
                }
            }
        }
        catch (Exception ex)
        {
            if (!_stopped) AppLogger.Write("IPC 处理客户端失败: " + ex.Message);
        }
        finally
        {
            _clients.TryRemove(server, out _);
        }
    }

    public void Dispose()
    {
        Stop();
    }
}
