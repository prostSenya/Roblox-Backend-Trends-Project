extern alias worker;

using System.Diagnostics;
using Xunit;
using WorkerSettings = worker::Roblox.Trends.Worker.WorkerSettings;

namespace Roblox.Trends.Persistence.Tests;

public sealed class WorkerStartupTests
{
	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData("   ")]
	public async Task MissingConnectionExitsWithSetupInstructionsInsteadOfUnhandledException(string? connection)
	{
		var startInfo = new ProcessStartInfo
		{
			FileName = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet",
			WorkingDirectory = AppContext.BaseDirectory,
			UseShellExecute = false,
			CreateNoWindow = true,
			RedirectStandardOutput = true,
			RedirectStandardError = true
		};
		startInfo.ArgumentList.Add("exec");
		startInfo.ArgumentList.Add("--runtimeconfig");
		startInfo.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "Roblox.Trends.Persistence.Tests.runtimeconfig.json"));
		startInfo.ArgumentList.Add("--depsfile");
		startInfo.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "Roblox.Trends.Persistence.Tests.deps.json"));
		startInfo.ArgumentList.Add(typeof(WorkerSettings).Assembly.Location);
		startInfo.Environment["DOTNET_ENVIRONMENT"] = "Production";
		startInfo.Environment.Remove("ConnectionStrings__Trends");
		startInfo.Environment.Remove("ConnectionStrings:Trends");
		startInfo.Environment.Remove("DOTNET_ConnectionStrings__Trends");
		if (connection is not null)
		{
			startInfo.ArgumentList.Add("--ConnectionStrings:Trends");
			startInfo.ArgumentList.Add(connection);
		}

		using var process = new Process { StartInfo = startInfo };
		Assert.True(process.Start());
		Task<string> output = process.StandardOutput.ReadToEndAsync();
		Task<string> error = process.StandardError.ReadToEndAsync();
		using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
		try
		{
			await process.WaitForExitAsync(timeout.Token);
			string diagnostic = await error;
			Assert.Equal(1, process.ExitCode);
			Assert.Contains("ConnectionStrings:Trends", diagnostic);
			Assert.Contains("LOCAL_DATABASE_SETUP.md", diagnostic);
			Assert.DoesNotContain("Unhandled exception", diagnostic);
			Assert.Equal(string.Empty, await output);
		}
		finally
		{
			if (process.HasExited == false)
			{
				process.Kill(entireProcessTree: true);
				await process.WaitForExitAsync();
			}
		}
	}
}
