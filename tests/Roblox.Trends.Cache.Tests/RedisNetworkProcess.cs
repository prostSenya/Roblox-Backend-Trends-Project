using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Roblox.Trends.Cache.Tests;

internal sealed class RedisNetworkProcess : IAsyncDisposable
{
	private const string ExpectedBinarySha256 = "8716CD03CF5A0FCD99D0E95F9B04F7983FB134345D6E5802A7F4259AF3658B6D";
	private readonly string _startScript;
	private readonly string _controlScript;
	private readonly string _user = "trends_task86";
	private readonly string _password = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
	private Process? _process;
	private Task<string>? _stdout;
	private Task<string>? _stderr;
	private int _linuxPid;
	private string? _startTicks;
	private int _generation;

	public RedisNetworkProcess(string repository, IReadOnlyList<Guid> snapshotIds)
	{
		string root = Path.Combine(repository, "artifacts", "verification", "task86", "redis");
		string binary = Path.Combine(root, "extracted", "usr", "bin", "redis-check-rdb");
		Assert.Equal(ExpectedBinarySha256, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(binary))));
		RunDirectory = Path.Combine(root, "run-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(RunDirectory);
		var listener = new TcpListener(IPAddress.Loopback, 0);
		listener.Start();
		Port = ((IPEndPoint)listener.LocalEndpoint).Port;
		listener.Stop();
		string run = LinuxPath(RunDirectory);
		string extracted = LinuxPath(Path.Combine(root, "extracted"));
		string passwordHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(_password))).ToLowerInvariant();
		string keyRules = string.Join(' ', snapshotIds.Select(id => "~" + Key(id)));
		File.WriteAllText(Path.Combine(RunDirectory, "users.acl"),
			$"user default off\nuser {_user} on #{passwordHash} resetkeys {keyRules} resetchannels -@all +auth +hello +ping +echo +info +client|setname +client|id +config|get +get +set +setex +psetex +del +unlink +pttl +exists\n");
		File.WriteAllText(Path.Combine(RunDirectory, "redis.conf"), $"""
			bind 127.0.0.1
			protected-mode yes
			port {Port}
			daemonize no
			supervised no
			databases 1
			save ""
			appendonly no
			maxmemory 32mb
			maxmemory-policy noeviction
			maxclients 64
			dir "{run}"
			pidfile "{run}/redis.pid"
			aclfile "{run}/users.acl"
			""" + "\n");
		_startScript = Path.Combine(RunDirectory, "start.sh");
		_controlScript = Path.Combine(RunDirectory, "control.sh");
		File.WriteAllText(_startScript, $"""
			#!/bin/bash
			set -euo pipefail
			if [ -n "$(ss -H -ltn 'sport = :{Port}')" ]; then exit 91; fi
			cd '{run}'
			export LD_LIBRARY_PATH='{extracted}/usr/lib/x86_64-linux-gnu'
			exec timeout --signal=TERM --kill-after=3s 150s '{extracted}/usr/bin/redis-server' '{run}/redis.conf'
			""" + "\n");
		File.WriteAllText(_controlScript, $"""
			#!/bin/bash
			set -euo pipefail
			if [ "$1" = closed ]; then [ -z "$(ss -H -ltn 'sport = :{Port}')" ]; exit; fi
			pid=$(cat '{run}/redis.pid')
			[[ "$pid" =~ ^[0-9]+$ ]]
			[ "$(readlink -f "/proc/$pid/exe")" = '{extracted}/usr/bin/redis-check-rdb' ]
			[ "$(readlink -f "/proc/$pid/cwd")" = '{run}' ]
			ticks=$(sed 's/^[^)]*) //' "/proc/$pid/stat" | cut -d ' ' -f20)
			if [ "$1" = identity ]; then printf '%s|%s' "$pid" "$ticks"; exit 0; fi
			[ "$1" = stop ] && [ "$pid" = "$2" ] && [ "$ticks" = "$3" ]
			kill -TERM "$pid"
			""" + "\n");
	}

	public string RunDirectory { get; }
	public int Port { get; }
	public string ConnectionString => $"127.0.0.1:{Port},user={_user},password={_password},tiebreaker=,configChannel=";

	public static string Key(Guid snapshotId) => $"roblox:trends:v1:snapshots:{snapshotId:D}";

	public async Task StartAsync()
	{
		Assert.Null(_process);
		_generation++;
		_process = Process.Start(WslStart(_startScript)) ?? throw new InvalidOperationException("Could not start owned WSL fixture.");
		_stdout = _process.StandardOutput.ReadToEndAsync();
		_stderr = _process.StandardError.ReadToEndAsync();
		using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(12));
		while (true)
		{
			if (_process.HasExited)
			{
				await SaveLogsAsync();
				throw new InvalidOperationException("Owned Redis exited during startup; inspect its ignored run logs.");
			}
			try
			{
				using var client = new TcpClient();
				await client.ConnectAsync(IPAddress.Loopback, Port, deadline.Token);
				break;
			}
			catch (SocketException)
			{
				await Task.Delay(100, deadline.Token);
			}
		}
		string[] identity = (await RunControlAsync("identity")).Split('|');
		Assert.Equal(2, identity.Length);
		_linuxPid = int.Parse(identity[0], CultureInfo.InvariantCulture);
		_startTicks = identity[1];
		File.WriteAllText(Path.Combine(RunDirectory, $"process-{_generation}.json"), JsonSerializer.Serialize(new
		{
			LinuxPid = _linuxPid, StartTicks = _startTicks, WindowsWrapperPid = _process.Id,
			Port, StartedUtc = DateTime.UtcNow, BinarySha256 = ExpectedBinarySha256, Persistence = false
		}));
	}

	public async Task StopAsync()
	{
		if (_process is null)
		{
			return;
		}
		if (_process.HasExited == false)
		{
			if (_linuxPid == 0)
			{
				string[] identity = (await RunControlAsync("identity")).Split('|');
				_linuxPid = int.Parse(identity[0], CultureInfo.InvariantCulture);
				_startTicks = identity[1];
			}
			await RunControlAsync("stop", _linuxPid.ToString(CultureInfo.InvariantCulture), _startTicks!);
			await _process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8));
		}
		await SaveLogsAsync();
		_process.Dispose();
		_process = null;
		_linuxPid = 0;
		_startTicks = null;
	}

	public async Task AssertAclDeniesAsync(params string[] command)
	{
		using var client = new TcpClient();
		await client.ConnectAsync(IPAddress.Loopback, Port).WaitAsync(TimeSpan.FromSeconds(3));
		await using NetworkStream stream = client.GetStream();
		using var reader = new StreamReader(stream, Encoding.UTF8, false, leaveOpen: true);
		await SendAsync(stream, ["AUTH", _user, _password]);
		Assert.Equal("+OK", await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(3)));
		await SendAsync(stream, command);
		string? reply = await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(3));
		Assert.StartsWith("-NOPERM", reply);
	}

	public async Task<string> ReadRunIdAsync()
	{
		string info = await ReadInfoAsync("server");
		Assert.Contains("redis_version:7.0.15", info);
		return info.Split('\n').Single(line => line.StartsWith("run_id:", StringComparison.Ordinal)).Trim();
	}

	public async Task AssertExpiryWriteCommandsAsync()
	{
		string stats = await ReadInfoAsync("commandstats");
		Assert.Contains("cmdstat_setex:calls=", stats);
		Assert.Contains("cmdstat_psetex:calls=", stats);
	}

	public async ValueTask DisposeAsync()
	{
		await StopAsync();
	}

	public async Task AssertStoppedAsync()
	{
		await RunControlAsync("closed");
		using var client = new TcpClient();
		try
		{
			await client.ConnectAsync(IPAddress.Loopback, Port).WaitAsync(TimeSpan.FromSeconds(2));
			// A WSL localhost relay may still accept a socket after the Linux listener has closed.
			await using NetworkStream stream = client.GetStream();
			await SendAsync(stream, ["PING"]);
			Assert.Equal(0, await stream.ReadAsync(new byte[1]).AsTask().WaitAsync(TimeSpan.FromSeconds(2)));
		}
		catch (Exception exception) when (exception is SocketException or IOException)
		{
			// Refused/reset relay and EOF all prove there is no Redis reply; Linux ss proved no listener.
		}
	}

	private static string LinuxPath(string path)
	{
		string full = Path.GetFullPath(path);
		if (full.Contains('\'') || full.Contains('"') || full.Contains('\n') || full.Length < 3 || full[1] != ':')
		{
			throw new InvalidOperationException("Unexpected fixture path.");
		}
		return "/mnt/" + char.ToLowerInvariant(full[0]) + full[2..].Replace('\\', '/');
	}

	private static ProcessStartInfo WslStart(string script, params string[] arguments)
	{
		var start = new ProcessStartInfo("wsl.exe")
		{
			UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
		};
		foreach (string argument in new[] { "-d", "Ubuntu-24.04", "--exec", "/bin/bash", LinuxPath(script) }.Concat(arguments))
		{
			start.ArgumentList.Add(argument);
		}
		return start;
	}

	private static Task SendAsync(NetworkStream stream, IReadOnlyList<string> command)
	{
		string request = $"*{command.Count}\r\n" + string.Concat(command.Select(value => $"${Encoding.UTF8.GetByteCount(value)}\r\n{value}\r\n"));
		return stream.WriteAsync(Encoding.UTF8.GetBytes(request)).AsTask();
	}

	private async Task<string> ReadInfoAsync(string section)
	{
		// Fixture diagnostics use RESP directly; production multiplexer retains AllowAdmin=false.
		using var client = new TcpClient();
		await client.ConnectAsync(IPAddress.Loopback, Port).WaitAsync(TimeSpan.FromSeconds(3));
		await using NetworkStream stream = client.GetStream();
		using var reader = new StreamReader(stream, Encoding.UTF8, false, leaveOpen: true);
		await SendAsync(stream, ["AUTH", _user, _password]);
		Assert.Equal("+OK", await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(3)));
		await SendAsync(stream, ["INFO", section]);
		string header = Assert.IsType<string>(await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(3)));
		Assert.StartsWith("$", header);
		int length = int.Parse(header[1..], CultureInfo.InvariantCulture);
		Assert.InRange(length, 1, 8192);
		var content = new char[length];
		Assert.Equal(length, await reader.ReadBlockAsync(content, 0, length).WaitAsync(TimeSpan.FromSeconds(3)));
		return new string(content);
	}

	private async Task<string> RunControlAsync(params string[] arguments)
	{
		using Process process = Process.Start(WslStart(_controlScript, arguments)) ?? throw new InvalidOperationException("Could not inspect owned Redis PID.");
		Task<string> stdout = process.StandardOutput.ReadToEndAsync();
		Task<string> stderr = process.StandardError.ReadToEndAsync();
		await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8));
		_ = await stderr;
		Assert.Equal(0, process.ExitCode);
		return (await stdout).Trim();
	}

	private async Task SaveLogsAsync()
	{
		if (_stdout is not null && _stderr is not null)
		{
			await File.WriteAllTextAsync(Path.Combine(RunDirectory, $"redis-{_generation}.stdout.log"), await _stdout);
			await File.WriteAllTextAsync(Path.Combine(RunDirectory, $"redis-{_generation}.stderr.log"), await _stderr);
		}
	}
}
