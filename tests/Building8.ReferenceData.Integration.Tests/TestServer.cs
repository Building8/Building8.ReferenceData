using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;

namespace Building8.ReferenceData.Integration.Tests;

internal sealed class TestServer : IAsyncDisposable
{
    private readonly WebApplication _app;
    public HttpClient Http { get; }

    private TestServer(WebApplication app)
    {
        _app = app;
        Http = new HttpClient { BaseAddress = new Uri(app.Urls.Single()), Timeout = TimeSpan.FromSeconds(20) };
    }

    public static async Task<TestServer> Start(string root, string[]? extraArgs = null,
        Action<WebApplicationBuilder>? configure = null)
    {
        var app = Host.Program.Build(["--root", root, "--urls", "http://127.0.0.1:0", .. extraArgs ?? []], configure);
        await app.StartAsync();
        return new TestServer(app);
    }

    public Task<JsonElement> Get(string url) => Http.GetFromJsonAsync<JsonElement>(url);

    public async ValueTask DisposeAsync()
    {
        Http.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}

public sealed class Demo : IAsyncLifetime
{
    private readonly DirectoryInfo _store = Directory.CreateTempSubdirectory("reference-integration-");
    public string Root => _store.FullName;

    public static string Repository
    {
        get
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Building8.ReferenceData.slnx")))
                directory = directory.Parent;
            return directory?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
        }
    }

    public static string Dll(string project) =>
        Path.Combine(AppContext.BaseDirectory, $"Building8.ReferenceData.{project}.dll");

    public static Task<string> Run(string project, string? input, params string[] arguments) =>
        RunForExit(project, input, 0, arguments);

    public static Task<string> RunForExit(string project, string? input, int expectedExit, params string[] arguments) =>
        RunConfigured(project, input, expectedExit, [], arguments);

    public static async Task<string> RunConfigured(string project, string? input, int expectedExit,
        Dictionary<string, string> environment, params string[] arguments)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = Repository,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var (key, value) in environment) start.Environment[key] = value;
        start.ArgumentList.Add(Dll(project));
        foreach (var argument in arguments) start.ArgumentList.Add(argument);

        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (input is not null) await process.StandardInput.WriteLineAsync(input);
        process.StandardInput.Close();
        try
        {
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(90));
        }
        finally
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        Assert.True(process.ExitCode == expectedExit, $"{await stderr}\n{await stdout}");
        return expectedExit == 0 ? await stdout : await stderr;
    }

    public async Task InitializeAsync() => await Run("Cli", null, "demo", "--root", Root);

    public Task DisposeAsync()
    {
        _store.Delete(recursive: true);
        return Task.CompletedTask;
    }
}
