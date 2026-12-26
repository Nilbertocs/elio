using Avalonia.Controls;
using Avalonia.Input;
using Elio.Core;
using Elio.UI;

namespace Elio.Tests;

/// <summary>Which system a server runs: how it is read, kept and forgotten, and what the server's menu makes of it.</summary>
public sealed class ServerSystemsTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("elio-systems-").FullName;

    private string Kept => Path.Combine(_folder, "server-systems.json");

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData("Darwin\n", ServerSystem.Mac)]
    [InlineData("Welcome to Darwin's server\r\nLinux\r\n", ServerSystem.Unix)]
    [InlineData("FreeBSD", ServerSystem.Unix)]
    [InlineData("MINGW64_NT-10.0-26100", ServerSystem.Windows)]
    [InlineData("'uname' is not recognized as an internal or external command", ServerSystem.Unknown)]
    [InlineData("This account may only copy files.", ServerSystem.Unknown)]
    [InlineData("", ServerSystem.Unknown)]
    [InlineData(null, ServerSystem.Unknown)]
    public void TheAnswer_IsRead(string? answer, ServerSystem system) => Assert.Equal(system, ServerSystems.Read(answer));

    [Fact]
    public void WhatWasLearned_IsThereTheNextTime_UntilTheServerMoves()
    {
        var host = new HostEntry { Address = "mac.example.invalid", Port = 22 };
        new ServerSystems(Kept).Learn(host, ServerSystem.Mac, [host]);

        var next = new ServerSystems(Kept);
        Assert.Equal(ServerSystem.Mac, next.Of(host));

        // That it did not say this time takes nothing away.
        next.Learn(host, ServerSystem.Unknown, [host]);
        Assert.Equal(ServerSystem.Mac, next.Of(host));

        host.Address = "other.example.invalid";
        Assert.Equal(ServerSystem.Unknown, next.Of(host));
        next.Learn(host, ServerSystem.Unix, [host]);
        Assert.Equal(ServerSystem.Unix, new ServerSystems(Kept).Of(host));
    }

    [Fact]
    public void OnlySavedServers_AreKept()
    {
        HostEntry gone = new() { Address = "a.example.invalid" }, here = new() { Address = "b.example.invalid" }, stranger = new() { Address = "c.example.invalid" };
        var systems = new ServerSystems(Kept);
        systems.Learn(gone, ServerSystem.Mac, [gone, here]);
        systems.Learn(here, ServerSystem.Windows, [here]);
        systems.Learn(stranger, ServerSystem.Unix, [here]);

        string file = File.ReadAllText(Kept);
        Assert.Contains(here.Id.ToString("N"), file, StringComparison.Ordinal);
        Assert.DoesNotContain(gone.Id.ToString("N"), file, StringComparison.Ordinal);
        Assert.DoesNotContain(stranger.Id.ToString("N"), file, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"SchemaVersion":1,"Servers":null}""")]
    public void AFileThatCannotBeRead_KnowsNothing(string content)
    {
        File.WriteAllText(Kept, content);
        Assert.Equal(ServerSystem.Unknown, new ServerSystems(Kept).Of(new HostEntry { Address = "a.example.invalid" }));
    }

    [Collection(WindowCollection.Name)]
    public sealed class InTheMenu(WindowFixture app)
    {
        private sealed class NoDesktop : IRdpConnector
        {
            public Task<IRdpSession> ConnectAsync(RdpTarget target, Func<string, Task<bool>> trust, CancellationToken cancellation) => throw new NotSupportedException();
        }

        [Theory]
        [InlineData(ServerSystem.Unknown)]
        [InlineData(ServerSystem.Mac)]
        [InlineData(ServerSystem.Windows)]
        [InlineData(ServerSystem.Unix)]
        public void OnlyTheScreensTheSystemHas_AreOffered(ServerSystem system) => app.Run(window =>
        {
            var host = new HostEntry { Name = "system-" + system, Address = "127.0.0.1", User = "alice" };
            IRdpConnector? before = RdpSupport.Connector;
            RdpSupport.Connector = new NoDesktop();
            AppServices.Library.Hosts.Add(host);
            AppServices.SaveLibrary();
            window.Settle();
            try
            {
                // Learned while the list is already there, as it is when the server is connected to.
                ServerSystems.Shared.Learn(host, system, AppServices.Library.Hosts);
                bool mac = system == ServerSystem.Mac;
                string[] offered = Offered();
                Assert.Equal(!mac, offered.Contains(L.T("Open remote desktop")));
                Assert.Equal(!mac, offered.Contains(L.T("Open remote desktop as…")));
                Assert.Equal(!mac && OperatingSystem.IsWindows(), offered.Contains(L.T("Open with Windows Remote Desktop")));
                Assert.Equal(WorkspaceView.MacScreenAvailable && (mac || system == ServerSystem.Unknown), offered.Contains(L.T("Open Mac screen")));
                Assert.Equal(!mac || !WorkspaceView.MacScreenAvailable, offered.Contains(L.T("Open VNC desktop…")));
                Assert.Contains(L.T("Open files"), offered);
            }
            finally
            {
                RdpSupport.Connector = before;
                AppServices.Library.Hosts.Remove(host);
                AppServices.SaveLibrary();
                window.Settle();
            }

            string[] Offered()
            {
                Border row = window.Find<Border>(host.Id, window.View.HostList);
                window.Click(row, MouseButton.Right);
                string[] entries = [.. row.ContextMenu!.Items.OfType<MenuItem>().Where(item => item.IsVisible).Select(item => (string)item.Header!)];
                window.Press(PhysicalKey.Escape);
                return entries;
            }
        });
    }
}
