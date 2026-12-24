using System.Net.Sockets;
using System.Text;
using System.Threading.Channels;
using ZC;
using ZC.LOG;

namespace RecipePhotoApp.Services;

public sealed record TcpClientSnapshot(bool IsConnected, string Host, int Port, string LastReceived, string Message);

/// <summary>TCP/IP 客户端：连接配置默认 127.0.0.1:8000，按行收发 UTF-8 文本。</summary>
[RegisterToIOC(LifetimeType.Singleton)]
public class TcpClientService : IDisposable
{
	public required ILogger ServiceLogger { get; init; }

	private readonly object _gate = new();
	private TcpClient? _client;
	private StreamReader? _reader;
	private StreamWriter? _writer;
	private CancellationTokenSource? _cts;
	private readonly Channel<string> _received = Channel.CreateBounded<string>(
		new BoundedChannelOptions(32)
		{
			SingleReader = true,
			SingleWriter = true,
			FullMode = BoundedChannelFullMode.DropOldest,
		});
	private TcpClientSnapshot _snapshot = new(false, "127.0.0.1", 8000, string.Empty, "未连接");

	public TcpClientSnapshot Snapshot => Volatile.Read(ref _snapshot);

	public bool Connect(string host, int port, out string error)
	{
		lock (_gate)
		{
			DisconnectLocked();
			if (string.IsNullOrWhiteSpace(host)) { error = "地址不能为空"; return false; }
			if (port < 1 || port > 65535) { error = "端口必须为 1..65535"; return false; }

			TcpClient? client = null;
			try
			{
				client = new TcpClient();
				using var timeout = new CancellationTokenSource(3000);
				client.ConnectAsync(host.Trim(), port, timeout.Token).AsTask().GetAwaiter().GetResult();
				client.NoDelay = true;
				NetworkStream stream = client.GetStream();
				_reader = new StreamReader(stream, Encoding.UTF8, false, 4096, true);
				_writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
				_client = client;
				_cts = new CancellationTokenSource();
				CancellationToken token = _cts.Token;
				StreamReader reader = _reader;
				_ = Task.Run(() => ReadLoopAsync(reader, client, token));
				Volatile.Write(ref _snapshot, new TcpClientSnapshot(true, host.Trim(), port, string.Empty, "已连接"));
				error = string.Empty;
				ServiceLogger.Info($"TCP 客户端已连接 {host}:{port}");
				return true;
			}
			catch (Exception ex)
			{
				try { client?.Dispose(); } catch { }
				error = ex is OperationCanceledException ? $"连接超时（{host}:{port}）" : ex.Message;
				Volatile.Write(ref _snapshot, new TcpClientSnapshot(false, host, port, string.Empty, error));
				ServiceLogger.Warn($"TCP 连接失败 {host}:{port}：{error}");
				return false;
			}
		}
	}

	public void Disconnect()
	{
		lock (_gate)
			DisconnectLocked();
	}

	public bool SendLine(string line)
	{
		lock (_gate)
		{
			if (_writer == null || !Snapshot.IsConnected) return false;
			try
			{
				_writer.WriteLine(line);
				ServiceLogger.Info("TCP 发送：" + line);
				return true;
			}
			catch (Exception ex)
			{
				ServiceLogger.Warn("TCP 发送失败：" + ex.Message);
				return false;
			}
		}
	}

	/// <summary>等待工作流取用下一行 TCP 回复；连接断开由调用方结合 Snapshot.IsConnected 判断。</summary>
	public Task<string> ReadLineAsync(CancellationToken token) => _received.Reader.ReadAsync(token).AsTask();

	/// <summary>丢弃触发信号之前遗留的回复，避免旧结果进入本轮判定。</summary>
	public void DrainReceivedLines()
	{
		lock (_gate)
		{
			while (_received.Reader.TryRead(out _)) { }
		}
	}

	private void DisconnectLocked()
	{
		CancellationTokenSource? cts = _cts;
		_cts = null;
		_reader = null;
		_writer = null;
		TcpClient? client = _client;
		_client = null;
		try { cts?.Cancel(); } catch { }
		try { client?.Dispose(); } catch { }
		try { cts?.Dispose(); } catch { }
		TcpClientSnapshot old = Snapshot;
		Volatile.Write(ref _snapshot, new TcpClientSnapshot(false, old.Host, old.Port, old.LastReceived, "未连接"));
		while (_received.Reader.TryRead(out _)) { }
	}

	private async Task ReadLoopAsync(StreamReader reader, TcpClient client, CancellationToken token)
	{
		try
		{
			while (!token.IsCancellationRequested)
			{
				string? line = await reader.ReadLineAsync(token).ConfigureAwait(false);
				if (line == null) break;
				lock (_gate)
				{
					if (!ReferenceEquals(_reader, reader)) return;
					TcpClientSnapshot old = Snapshot;
					Volatile.Write(ref _snapshot, old with { IsConnected = true, LastReceived = line, Message = "已连接" });
					_received.Writer.TryWrite(line);
				}
				ServiceLogger.Info("TCP 收到：" + line);
			}
			if (!token.IsCancellationRequested)
			{
				lock (_gate)
				{
					if (ReferenceEquals(_reader, reader))
					{
						TcpClientSnapshot old = Snapshot;
						Volatile.Write(ref _snapshot, old with { IsConnected = false, Message = "远端已断开" });
					}
				}
			}
		}
		catch (OperationCanceledException) { }
		catch (ObjectDisposedException) { }
		catch (Exception ex)
		{
			if (!token.IsCancellationRequested)
			{
				lock (_gate)
				{
					if (ReferenceEquals(_reader, reader))
					{
						TcpClientSnapshot old = Snapshot;
						Volatile.Write(ref _snapshot, old with { IsConnected = false, Message = "连接中断：" + ex.Message });
					}
				}
				ServiceLogger.Warn("TCP 连接中断：" + ex.Message);
			}
		}
	}

	public void Dispose() => Disconnect();
}
