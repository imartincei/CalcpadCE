using System.Diagnostics;

namespace Calcpad.Tests;

/// <summary>The markers that keep the VS Code server running while a window is open.</summary>
public sealed class ClientWatchdogTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("calcpad-clients-").FullName;
    private string Clients => Path.Combine(_root, "clients");
    private string StopFlag => Path.Combine(Clients, $"stopping-{Environment.ProcessId}");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Marker(int pid)
    {
        Directory.CreateDirectory(Clients);
        var path = Path.Combine(Clients, pid.ToString());
        File.WriteAllText(path, "");
        return path;
    }

    [Fact]
    public void RunningClient_IsLive_AndBlocksTheStop()
    {
        var marker = Marker(Environment.ProcessId);

        Assert.True(Program.HasLiveClient(Clients));
        Assert.False(Program.TryClaimStop(Clients));
        Assert.False(File.Exists(StopFlag));
        Assert.True(File.Exists(marker));
    }

    [Fact]
    public void DeadClient_IsDropped_AndTheStopIsFlagged()
    {
        var marker = Marker(int.MaxValue);

        Assert.True(Program.TryClaimStop(Clients));
        Assert.True(File.Exists(StopFlag));
        Assert.False(File.Exists(marker));
    }

    [Fact]
    public void ReusedPid_IsNotAClient()
    {
        var marker = Marker(Environment.ProcessId);
        using var self = Process.GetCurrentProcess();
        File.SetLastWriteTimeUtc(marker, self.StartTime.ToUniversalTime().AddMinutes(-1));

        Assert.False(Program.HasLiveClient(Clients));
    }

    [Fact]
    public void Uninstalled_StopsWithoutRecreatingTheFolder()
    {
        var clients = Path.Combine(_root, "gone", "clients");

        Assert.True(Program.TryClaimStop(clients));
        Assert.False(Directory.Exists(Path.Combine(_root, "gone")));
    }

    [Fact]
    public void OnlyItsOwnLock_IsRemoved()
    {
        var path = Path.Combine(_root, "lock");

        File.WriteAllText(path, $"{{\"pid\":{int.MaxValue}}}");
        Program.RemoveOwnLock(path);
        Assert.True(File.Exists(path));

        File.WriteAllText(path, $"{{\"pid\":{Environment.ProcessId}}}");
        Program.RemoveOwnLock(path);
        Assert.False(File.Exists(path));
    }
}
