using System.IO.Pipes;
using Avalonia.Threading;

namespace PostDesk.Services;

/// <summary>
/// 跨平台单实例服务（参考 Downio SingleInstanceService 实现）。
/// Windows 使用命名 Mutex；Linux / macOS 上命名 Mutex 在部分桌面环境（如 XFCE 菜单启动）下无法跨进程互斥，
/// 改为独占 FileStream（内核级 flock，进程异常退出时由内核自动释放）。
/// </summary>
public sealed class SingleInstanceService : IDisposable
{
    private readonly Mutex? _mutex;
    private readonly FileStream? _lockFile;
    private readonly string _pipeName;
    private readonly CancellationTokenSource _cts = new();
    private Action? _onActivate;
    private Task? _listenerTask;

    private SingleInstanceService(Mutex? mutex, FileStream? lockFile, string pipeName)
    {
        _mutex = mutex;
        _lockFile = lockFile;
        _pipeName = pipeName;
    }

    // Unix 下的 NamedPipe 底层是 /tmp 中的 domain socket，拼接用户名隔离多用户环境
    private static string GetPipeName(string appId) =>
        OperatingSystem.IsWindows() ? appId : $"{appId}-{Environment.UserName}";

    public static bool TryCreate(string appId, out SingleInstanceService? instance)
    {
        if (!OperatingSystem.IsWindows())
            return TryCreateWithLockFile(appId, out instance);

        var mutexName = $"Local\\{appId}";
        var createdNew = false;
        Mutex? mutex = null;

        try
        {
            mutex = new Mutex(true, mutexName, out createdNew);
        }
        catch
        {
            createdNew = true;
        }

        if (!createdNew)
        {
            mutex?.Dispose();
            instance = null;
            return false;
        }

        instance = new SingleInstanceService(mutex!, null, GetPipeName(appId));
        return true;
    }

    // Linux 下命名 Mutex 跨桌面菜单启动时可能无法互斥，改用独占 FileStream（flock），进程退出内核自动释放
    private static bool TryCreateWithLockFile(string appId, out SingleInstanceService? instance)
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), appId);
        FileStream? lockFile;
        try
        {
            Directory.CreateDirectory(dir);
            lockFile = new FileStream(
                Path.Combine(dir, "instance.lock"),
                FileMode.OpenOrCreate,
                FileAccess.ReadWrite,
                FileShare.None);
        }
        catch (IOException)
        {
            instance = null;
            return false;
        }
        catch
        {
            lockFile = null;
        }

        instance = new SingleInstanceService(null, lockFile, GetPipeName(appId));
        return true;
    }

    public static bool NotifyExisting(string appId)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(2);

        while (DateTimeOffset.UtcNow < deadline)
        {
            try
            {
                using var client = new NamedPipeClientStream(".", GetPipeName(appId), PipeDirection.Out);
                client.Connect(150);
                using var writer = new StreamWriter(client) { AutoFlush = true };
                writer.WriteLine("activate");
                return true;
            }
            catch
            {
                Thread.Sleep(100);
            }
        }

        return false;
    }

    public void SetActivateHandler(Action onActivate)
    {
        _onActivate = onActivate;
        _listenerTask ??= Task.Run(ListenAsync);
    }

    private async Task ListenAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(
                    _pipeName,
                    PipeDirection.In,
                    1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous);

                await server.WaitForConnectionAsync(_cts.Token).ConfigureAwait(false);

                using var reader = new StreamReader(server);
                var line = await reader.ReadLineAsync(_cts.Token).ConfigureAwait(false);

                if (string.Equals(line, "activate", StringComparison.OrdinalIgnoreCase))
                {
                    var handler = _onActivate;
                    if (handler is not null)
                        Dispatcher.UIThread.Post(handler);
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch
            {
                // 避免短暂管道异常导致监听循环提前退出
            }
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        _cts.Dispose();

        try
        {
            _mutex?.ReleaseMutex();
        }
        catch
        {
        }

        _mutex?.Dispose();
        _lockFile?.Dispose();
    }
}
