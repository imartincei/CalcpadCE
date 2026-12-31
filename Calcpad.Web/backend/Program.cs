using Calcpad.Server;
using Calcpad.Server.Services;
using System.Net;
using System.Runtime.InteropServices;

// Non-blocking stdout/stderr — see ConsoleRelay for why an auto-flushing writer wedges us.
FileLogger.InstallConsoleRelay();

// Hot endpoints are synchronous and block, so a burst outruns the ~1-2/sec injection rate.
ThreadPool.GetMinThreads(out _, out var minIoThreads);
ThreadPool.SetMinThreads(Math.Max(Environment.ProcessorCount * 4, 32), minIoThreads);

// Set up global exception handling
AppDomain.CurrentDomain.UnhandledException += (sender, e) =>
{
    FileLogger.LogCrash((Exception)e.ExceptionObject, "AppDomain.UnhandledException");
};

TaskScheduler.UnobservedTaskException += (sender, e) =>
{
    FileLogger.LogCrash(e.Exception, "TaskScheduler.UnobservedTaskException");
    e.SetObserved();
};

// Fires on Environment.Exit and clean Main return, but NOT on FailFast or StackOverflow.
AppDomain.CurrentDomain.ProcessExit += (sender, e) =>
{
    FileLogger.LogInfo("ProcessExit fired", $"ExitCode={Environment.ExitCode}");
    FileLogger.Flush();
};

try
{
    FileLogger.LogInfo("Starting Calcpad Server");

    // Set default environment variables if not set
    Environment.SetEnvironmentVariable("CALCPAD_HOST", Environment.GetEnvironmentVariable("CALCPAD_HOST") ?? "127.0.0.1");

    // Our own CLI flags, pulled out before the rest goes to ASP.NET.
    // --port-file <path>          Bound base URL, for hosts discovering a random-port server.
    // --exit-on-stdin-close       Exit on stdin EOF. Default when piped; CALCPAD_DETACHED=1 opts out.
    // --no-exit-on-stdin-close    Force off. Tauri uses --parent-pid instead.
    // --parent-pid <pid>          Poll that PID every 2s; exit when it disappears.
    // --client-dir <dir>          Markers named by client PID; exit once none has been live for 10s.
    // --lock-file <path>          Deleted on that exit if it names this process.
    string? portFile = null;
    bool? exitOnStdinCloseExplicit = null;
    int? parentPid = null;
    string? clientDir = null;
    string? lockFile = null;
    var passthroughArgs = new List<string>(args.Length);
    for (int i = 0; i < args.Length; i++)
    {
        if (args[i] == "--port-file" && i + 1 < args.Length)
        {
            portFile = args[++i];
        }
        else if (args[i] == "--exit-on-stdin-close")
        {
            exitOnStdinCloseExplicit = true;
        }
        else if (args[i] == "--no-exit-on-stdin-close")
        {
            exitOnStdinCloseExplicit = false;
        }
        else if (args[i] == "--parent-pid" && i + 1 < args.Length
                 && int.TryParse(args[++i], out var pidValue))
        {
            parentPid = pidValue;
        }
        else if (args[i] == "--client-dir" && i + 1 < args.Length)
        {
            clientDir = args[++i];
        }
        else if (args[i] == "--lock-file" && i + 1 < args.Length)
        {
            lockFile = args[++i];
        }
        else
        {
            passthroughArgs.Add(args[i]);
        }
    }
    var forwardedArgs = passthroughArgs.ToArray();

    if (parentPid is int watchedPid)
    {
        FileLogger.LogVerbose("Parent PID watchdog enabled", watchedPid.ToString());
        _ = Task.Run(async () =>
        {
            while (true)
            {
                try
                {
                    // Disposed: undisposed, this leaks a native handle every 2s to the finalizer.
                    using var parent = System.Diagnostics.Process.GetProcessById(watchedPid);
                }
                catch (ArgumentException)
                {
                    FileLogger.LogInfo("Parent process gone — shutting down", watchedPid.ToString());
                    if (!string.IsNullOrEmpty(portFile))
                    {
                        try { if (File.Exists(portFile)) File.Delete(portFile); } catch { /* best-effort */ }
                    }
                    Environment.Exit(0);
                    return;
                }
                catch { /* transient — retry next tick */ }
                await Task.Delay(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
        });
    }

    // EOF watchdog: on when stdin is piped, since that parent can die and orphan us.
    // CALCPAD_DETACHED=1 opts out — VS Code shares one server across windows (see --client-dir).
    bool detached = Environment.GetEnvironmentVariable("CALCPAD_DETACHED") == "1";
    bool exitOnStdinClose = exitOnStdinCloseExplicit ?? (Console.IsInputRedirected && !detached);

    // Defaults next to the binary. Always wiped at startup, so no frontend reads a dead URL.
    if (portFile == null && !detached)
    {
        portFile = Path.Combine(AppContext.BaseDirectory, ".calcpad-server.port");
    }
    if (!string.IsNullOrEmpty(portFile))
    {
        try { if (File.Exists(portFile)) File.Delete(portFile); } catch { /* best-effort */ }
    }

    if (exitOnStdinClose && Console.IsInputRedirected)
    {
        // stdin stays open until the parent dies, so EOF is the death signal for any
        // stdio-piping parent (build scripts, raw shells).
        _ = Task.Run(async () =>
        {
            try
            {
                while (await Console.In.ReadLineAsync().ConfigureAwait(false) != null) { /* drain */ }
                FileLogger.LogInfo("stdin EOF; parent likely exited — shutting down");
            }
            catch (Exception ex)
            {
                FileLogger.LogWarning("watchdog error", ex.Message);
            }

            // Environment.Exit bypasses ApplicationStopping, so clear the port file here.
            if (!string.IsNullOrEmpty(portFile))
            {
                try { if (File.Exists(portFile)) File.Delete(portFile); } catch { /* best-effort */ }
            }
            Environment.Exit(0);
        });
    }

    // With neither --urls nor CALCPAD_PORT, take an OS-assigned port over the legacy 9420:
    // what sidecar launches want, and it kills the "address already in use" orphan case.
    // Callers passing either one keep their existing behavior.
    bool hasExplicitUrls = forwardedArgs.Any(a => a == "--urls");
    bool hasExplicitPort = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CALCPAD_PORT"));
    if (!hasExplicitUrls && !hasExplicitPort)
    {
        // Kestrel rejects "localhost:0" for dynamic binding — must be the loopback IP.
        forwardedArgs = forwardedArgs.Concat(new[] { "--urls", "http://127.0.0.1:0" }).ToArray();
        FileLogger.LogVerbose("No explicit URL or port set", "defaulting to http://127.0.0.1:0 (random free port)");
    }
    else if (!hasExplicitUrls)
    {
        // CALCPAD_PORT set — keep the legacy 9420 default through GetServerUrl.
        Environment.SetEnvironmentVariable("CALCPAD_PORT", Environment.GetEnvironmentVariable("CALCPAD_PORT") ?? "9420");
    }

    // A malformed appsettings.json would otherwise surface as an opaque host-builder crash.
    if (CalcpadApiService.IgnoreSettingsFiles)
    {
        FileLogger.LogWarning("Ignoring appsettings files", $"{CalcpadApiService.IgnoreSettingsEnvVar}=1; using built-in defaults");
    }
    else if (Program.FindInvalidSettingsFile() is string settingsError)
    {
        FileLogger.LogError("Invalid configuration file", new InvalidDataException(settingsError));
        Console.Error.WriteLine($"{Program.ConfigErrorPrefix}{settingsError}");
        FileLogger.Flush();
        Environment.Exit(Program.ConfigErrorExitCode);
    }

    // Create and configure web application using shared service
    var (app, serverUrl) = CalcpadApiService.CreateConfiguredApp(forwardedArgs);

    // Server mode (non-localhost) is unfinished — the remote-include path is being reworked.
    // Crash early on any non-loopback URL.
    foreach (var u in serverUrl.Split(';', StringSplitOptions.RemoveEmptyEntries))
    {
        if (!Program.IsLoopbackUrl(u))
            throw new InvalidOperationException(
                $"Calcpad server is bound to '{u}' which is not localhost. " +
                "Server mode is in development and not yet supported. " +
                "Set CALCPAD_HOST=127.0.0.1 or pass --urls http://127.0.0.1:<port>.");
    }

    FileLogger.LogInfo("Starting console application", serverUrl);

    // Interactive runs only — piped into a host's Output panel this is just noise.
    if (!Console.IsOutputRedirected)
    {
        Console.WriteLine($"Calcpad Server starting at {serverUrl}");
        Console.WriteLine("Press Ctrl+C to stop the server.");
        Console.WriteLine($"API Documentation: {serverUrl}/swagger");
    }

    var cts = new CancellationTokenSource();

    // SIGINT and SIGTERM on all platforms; Console.CancelKeyPress only covers SIGINT. Nothing
    // may escape: these run on the signal thread, where an exception kills us with no log.
    void RequestShutdown(PosixSignalContext ctx, string signal)
    {
        try
        {
            FileLogger.LogInfo($"Received {signal}, shutting down");
            ctx.Cancel = true;
            cts.Cancel();
        }
        catch (Exception ex)
        {
            FileLogger.LogError($"{signal} handler failed", ex);
        }
    }

    using var sigIntReg = PosixSignalRegistration.Create(PosixSignal.SIGINT, ctx => RequestShutdown(ctx, "SIGINT"));
    using var sigTermReg = PosixSignalRegistration.Create(PosixSignal.SIGTERM, ctx => RequestShutdown(ctx, "SIGTERM"));

    // Log ASP.NET Core lifetime transitions so graceful-shutdown progress is visible.
    var lifetime = app.Services.GetRequiredService<IHostApplicationLifetime>();
    lifetime.ApplicationStopping.Register(() => FileLogger.LogVerbose("ApplicationStopping"));
    lifetime.ApplicationStopped.Register(() => FileLogger.LogVerbose("ApplicationStopped"));

    // The check above validates intent (the UseUrls string); a Kestrel:Endpoints section
    // overrides it entirely. app.Urls is ground truth, re-checked here before the port-file
    // writer so `bindingRejected` is already set when that runs.
    var bindingRejected = false;
    lifetime.ApplicationStarted.Register(() =>
    {
        foreach (var bound in app.Urls)
        {
            if (Program.IsLoopbackUrl(bound)) continue;
            bindingRejected = true;
            FileLogger.LogError(
                $"Bound to non-loopback address '{bound}' — shutting down",
                new InvalidOperationException("non-loopback binding"));
            Console.Error.WriteLine($"ERROR: refusing to serve on non-loopback address '{bound}'.");
            lifetime.StopApplication();
            return;
        }
    });

    // The bound URL, once Kestrel is listening. Tauri polls this to find a random-port server.
    if (!string.IsNullOrEmpty(portFile))
    {
        lifetime.ApplicationStarted.Register(() =>
        {
            // A rejected binding is being torn down; its URL would point at a dying server.
            if (bindingRejected) return;
            try
            {
                // First listening URL — wildcard/random bindings are concrete by now.
                var addresses = app.Urls.ToList();
                var bound = addresses.FirstOrDefault() ?? serverUrl;
                // Linux defaults this into the 1777 temp dir. Tighten while still empty, so
                // the URL is never briefly world-readable.
                using (File.Create(portFile)) { }
                if (!OperatingSystem.IsWindows())
                    File.SetUnixFileMode(portFile, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                File.WriteAllText(portFile, bound);
                FileLogger.LogInfo("Wrote port file", $"{portFile} -> {bound}");
            }
            catch (Exception ex)
            {
                FileLogger.LogError($"Failed to write port file {portFile}", ex);
            }
        });
        lifetime.ApplicationStopping.Register(() =>
        {
            try { if (File.Exists(portFile)) File.Delete(portFile); } catch { /* best-effort */ }
        });
    }

    // The VS Code server outlives its spawner, so it exits with its last window instead.
    if (!string.IsNullOrEmpty(clientDir))
    {
        Program.RemoveStaleStopFlags(clientDir);
        _ = Task.Run(async () =>
        {
            var unused = System.Diagnostics.Stopwatch.StartNew();
            while (!cts.IsCancellationRequested)
            {
                try
                {
                    if (Program.HasLiveClient(clientDir))
                        unused.Restart();
                    else if (unused.Elapsed >= TimeSpan.FromSeconds(10) && Program.TryClaimStop(clientDir))
                    {
                        FileLogger.LogInfo("No client left — shutting down");
                        if (lockFile != null) Program.RemoveOwnLock(lockFile);
                        cts.Cancel();
                        return;
                    }
                }
                catch (Exception ex)
                {
                    FileLogger.LogWarning("Client watchdog error", ex.Message);
                }
                await Task.Delay(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
        });
    }

    var runTask = Task.Run(async () =>
    {
        try
        {
            await app.RunAsync();
        }
        catch (Exception ex)
        {
            FileLogger.LogCrash(ex, "Web application");
        }
    });

    try
    {
        await Task.Delay(-1, cts.Token);
    }
    catch (OperationCanceledException)
    {
        if (!Console.IsOutputRedirected) Console.WriteLine("Shutting down...");
        await app.StopAsync();
    }

    FileLogger.LogInfo("Application shutdown complete");
}
catch (Exception ex)
{
    FileLogger.LogCrash(ex, "Console application");
    Console.WriteLine($"ERROR: {ex.Message}");
    Console.WriteLine($"Log file: {FileLogger.GetLogFilePath()}");
    FileLogger.Flush();
    throw;
}

// createdump vars (DOTNET_DbgEnableMiniDump etc.) must be in the child env before the runtime
// starts — too late from Main. server-manager.ts owns them at spawn time.

internal static partial class Program
{
    /// <summary>EX_CONFIG from sysexits.h. Hosts match on it to skip auto-restart.</summary>
    internal const int ConfigErrorExitCode = 78;
    internal const string ConfigErrorPrefix = "CONFIG ERROR: ";

    private const string StopFlagPrefix = "stopping-";

    /// <summary>Deletes dead clients' markers; true if a live one remains.</summary>
    internal static bool HasLiveClient(string clientDir)
    {
        if (!Directory.Exists(clientDir)) return false;
        var live = false;
        foreach (var marker in Directory.EnumerateFiles(clientDir))
        {
            if (!int.TryParse(Path.GetFileName(marker), out var pid)) continue;
            if (IsClientRunning(pid, File.GetLastWriteTimeUtc(marker)))
                live = true;
            else
                File.Delete(marker);
        }
        return live;
    }

    private static bool IsClientRunning(int pid, DateTime markerWritten)
    {
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById(pid);
            // Started after the marker was last written: the PID was reused
            return process.StartTime.ToUniversalTime() <= markerWritten.AddSeconds(5);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return false;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return true;
        }
    }

    /// <summary>
    /// Flags this process as exiting, unless a client turned up. The flag comes first:
    /// a client writes its marker, then reads the flag, so one of us sees the other.
    /// </summary>
    internal static bool TryClaimStop(string clientDir)
    {
        // Uninstalled: nothing to flag, and nothing to recreate
        if (!Directory.Exists(Path.GetDirectoryName(clientDir))) return true;
        var flag = Path.Combine(clientDir, StopFlagPrefix + Environment.ProcessId);
        Directory.CreateDirectory(clientDir);
        File.WriteAllText(flag, "");
        if (!HasLiveClient(clientDir)) return true;
        File.Delete(flag);
        return false;
    }

    /// <summary>Flags outlive their server, so the next one clears them.</summary>
    internal static void RemoveStaleStopFlags(string clientDir)
    {
        try
        {
            if (!Directory.Exists(clientDir)) return;
            foreach (var flag in Directory.EnumerateFiles(clientDir, StopFlagPrefix + "*"))
            {
                if (int.TryParse(Path.GetFileName(flag)[StopFlagPrefix.Length..], out var pid)
                    && (pid == Environment.ProcessId || !IsClientRunning(pid, DateTime.UtcNow)))
                    File.Delete(flag);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            FileLogger.LogWarning("Stop flag cleanup failed", ex.Message);
        }
    }

    internal static void RemoveOwnLock(string lockFile)
    {
        try
        {
            bool ours;
            using (var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(lockFile)))
                ours = json.RootElement.GetProperty("pid").GetInt64() == Environment.ProcessId;
            if (ours) File.Delete(lockFile);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
            or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException)
        {
            // Gone or unreadable: the extension discards it
        }
    }

    /// <summary>
    /// Loads the appsettings files the host builder will load, through the same JSON
    /// configuration provider. Returns a user-facing message for the first bad one.
    /// </summary>
    internal static string? FindInvalidSettingsFile()
    {
        var environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT")
            ?? Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT")
            ?? "Production";

        foreach (var name in new[] { "appsettings.json", $"appsettings.{environment}.json" })
        {
            var path = Path.Combine(AppContext.BaseDirectory, name);
            if (!File.Exists(path)) continue;
            try
            {
                new Microsoft.Extensions.Configuration.ConfigurationBuilder()
                    .AddJsonFile(path, optional: false, reloadOnChange: false)
                    .Build();
            }
            catch (InvalidDataException ex)
            {
                Exception cause = ex;
                while (cause.InnerException != null && cause is not System.Text.Json.JsonException)
                    cause = cause.InnerException;

                // Reader messages end with a 0-based "LineNumber: n | BytePositionInLine: n."
                var reason = System.Text.RegularExpressions.Regex
                    .Replace(cause.Message.Split(" LineNumber:")[0], @"\s+", " ").Trim();
                if (cause is not System.Text.Json.JsonException json)
                    return $"{path} is not a valid settings file: {reason}";

                var where = json.LineNumber is long line
                    ? $" (line {line + 1}, column {(json.BytePositionInLine ?? 0) + 1})"
                    : "";
                var hint = reason.Contains("escapable character")
                    ? " In Windows paths use forward slashes (C:/Program Files/...) or doubled backslashes."
                    : "";
                return $"{path} is not valid JSON{where}: {reason}{hint}";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return $"{path} could not be read: {ex.Message}";
            }
        }
        return null;
    }

    /// <summary>
    /// True if the URL's host is loopback. Gates server-mode bindings for now.
    /// </summary>
    internal static bool IsLoopbackUrl(string urlString)
    {
        if (!Uri.TryCreate(urlString, UriKind.Absolute, out var uri)) return false;
        return IsLoopbackHost(uri.Host);
    }

    /// <summary>
    /// True for a bare hostname denoting this machine — no scheme or port, as in a
    /// <c>Host</c> header.
    /// </summary>
    internal static bool IsLoopbackHost(string host)
    {
        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)) return true;
        // Uri.Host keeps IPv6 literals in brackets; IPAddress.TryParse wants them bare.
        var bare = host.StartsWith('[') && host.EndsWith(']') ? host[1..^1] : host;
        return IPAddress.TryParse(bare, out var ip) && IPAddress.IsLoopback(ip);
    }
}
