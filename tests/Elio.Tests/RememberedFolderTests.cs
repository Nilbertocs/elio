using System.Text;
using Elio.Core;
using Elio.Terminal;
using Elio.UI;
using Elio.UI.Files;
using static Elio.Tests.SshdInWindow;

namespace Elio.Tests;

/// <summary>Terminals and lists of files on a server that come back in the folder they were in.</summary>
[Collection(WindowCollection.Name)]
public sealed class RememberedFolderTests(WindowFixture app)
{
    // No password is known for it, so what is brought back waits for a click and nothing has to be reached here.
    private static HostEntry Server(string? script = null) => new() { Id = Guid.NewGuid(), Name = "one", Address = "server.example.invalid", User = "me", LoginScript = script };

    private static PaneLayout Saved(WorkspaceView workspace) => workspace.ExportTabs().Last().Root;

    private static TerminalPane Restored(WindowDriver window, HostEntry server, string folder)
    {
        WorkspaceView workspace = window.View.Workspace;
        workspace.Restore(new SessionLayout { Tabs = [new TabLayout { Root = new PaneLayout { HostId = server.Id, Directory = folder } }] }, id => id == server.Id ? server : null);
        return (TerminalPane)workspace.Tabs[^1].AllPanes.Single();
    }

    // As if the pane had been connected: a session the test plays the server of, which says that the shell is in its home.
    private static void Connected(WindowDriver window, TerminalPane pane, Action<TerminalSession, ScriptedTransport> whilePending, Action<ScriptedTransport> after)
    {
        var transport = new ScriptedTransport();
        var session = new TerminalSession(transport, 80, 24);
        string answer = "/home/me";
        var folder = new TerminalFolder((_, _) => Task.FromResult<string?>(answer), () => session.EnteredAt);
        pane.Folder = folder;
        session.Start();
        try
        {
            Task back = WorkspaceView.GoBackAsync(pane, session);
            window.Settle();
            whilePending(session, transport);
            answer = "/srv/it's here";
            folder.Printed();
            window.Until(() => back.IsCompleted, "the way back");
            after(transport);
        }
        finally
        {
            Task ended = session.DisposeAsync().AsTask();
            window.Until(() => ended.IsCompleted, "the end of the session");
        }
    }

    private static string Heard(WindowDriver window, ScriptedTransport transport)
    {
        for (int i = 0; i < 5; i++)
        {
            window.Settle();
            Thread.Sleep(20);
        }

        return Encoding.UTF8.GetString(transport.HeardSoFar());
    }

    [EngineFact]
    public void AShellIsTakenBackToItsFolder_OnceItsPromptIsThere() => app.Run(window =>
    {
        TerminalPane pane = Restored(window, Server(), "/srv/it's here");
        Assert.Equal("/srv/it's here", Saved(window.View.Workspace).Directory);

        Connected(window, pane, (_, transport) => Assert.Empty(Heard(window, transport)), transport =>
        {
            Assert.Equal(" cd '/srv/it'\\''s here'\r", Heard(window, transport));
            Assert.Null(pane.StartDirectory);
            Assert.Equal("/srv/it's here", pane.Folder!.Path);
            Assert.Equal("/srv/it's here", Saved(window.View.Workspace).Directory);
        });
    });

    [EngineFact]
    public void WhoBeganToType_IsNotInterrupted() => app.Run(window =>
    {
        TerminalPane pane = Restored(window, Server(), "/srv");
        Connected(window, pane, (session, _) => session.SendText("ls"), transport => Assert.Equal("ls", Heard(window, transport)));
        Assert.Null(pane.StartDirectory);
    });

    [EngineTheory]
    [InlineData("/home/me", null)] // it is there already
    [InlineData("/C:/Users/me", null)] // Windows, whose shells do not agree on how to go there
    [InlineData("/srv\nreboot", null)]
    [InlineData("srv", null)]
    [InlineData("/srv", "menu")] // the script may have started something that would get the command
    public void NothingIsTyped_WhereItIsNotNeededOrCouldGoWrong(string folder, string? script) => app.Run(window =>
    {
        TerminalPane pane = Restored(window, Server(script), folder);
        Connected(window, pane, (_, _) => { }, transport => Assert.Empty(Heard(window, transport)));
        if (script is not null) Assert.Null(Saved(window.View.Workspace).Directory);
    });

    [Fact]
    public void ListsOfFiles_BeginWhereTheyWere_AlsoWhenTheyWereNotConnectedMeanwhile() => app.Run(window =>
    {
        HostEntry one = Server(), two = Server();
        WorkspaceView workspace = window.View.Workspace;
        HostEntry? Find(Guid id) => id == one.Id ? one : id == two.Id ? two : null;
        var saved = new PaneLayout { HostId = one.Id, Files = true, OtherHostId = two.Id, Directory = "/srv", OtherDirectory = "/var/log" };
        workspace.Restore(new SessionLayout { Tabs = [new TabLayout { Root = saved }] }, Find);

        FilesView view = ((FilesPane)workspace.Tabs[0].AllPanes.Single()).View;
        Assert.Equal(("/srv", "/var/log"), (view.Remote.FirstFolder, view.Local.FirstFolder));
        PaneLayout again = Saved(workspace);
        Assert.Equal((one.Id, two.Id, true, "/srv", "/var/log"), (again.HostId, again.OtherHostId, again.Files, again.Directory, again.OtherDirectory));

        // Of two servers one is gone: the other's folder goes with it.
        workspace.Restore(new SessionLayout { Tabs = [new TabLayout { Root = saved }] }, id => id == two.Id ? two : null);
        Assert.Equal("/var/log", ((FilesPane)workspace.Tabs[1].AllPanes.Single()).View.Remote.FirstFolder);
    });

    [SshdFact]
    public void OnAServer_ATabThatIsReopened_AndOneThatIsSaved_AreInTheFolderAgain() => app.Run(window =>
    {
        Task<string> made = ShellSshdIntegrationTests.OutsideAsync("d=$(readlink -f \"$(mktemp -d)\"); mkdir \"$d/b c\"; printf %s \"$d\"");
        Finish(window, made, "a folder");
        string folder = made.Result + "/b c";
        try
        {
            Open(window, first =>
            {
                WorkspaceView workspace = window.View.Workspace;
                Do(window, first, $"cd '{folder}'");
                Assert.NotEqual(folder, first.Folder!.Path);
                Finish(window, workspace.CloseActivePaneAsync(), "the tab to close");
                Assert.Empty(workspace.Tabs);

                workspace.ReopenClosedTab();
                var pane = (TerminalPane)workspace.Tabs.Single().AllPanes.Single();
                window.Until(() => pane.Folder?.Path == folder, "the way back");
                Assert.Contains($" cd '{folder}'", Screen(pane));
                Do(window, pane, "echo in:$PWD:");
                Assert.Contains($"in:{folder}:", Screen(pane));

                // So is the list of its files, in a tab of its own.
                Task<FilesPane?> files = workspace.OpenFilesAsync(first.Host);
                Finish(window, files, "the files");
                window.Until(() => files.Result!.View.Remote.CurrentPath.Length > 0, "the list of files");
                Finish(window, files.Result!.View.Remote.NavigateAsync(folder), "the folder");
                Finish(window, workspace.CloseActivePaneAsync(), "the files to close");
                workspace.ReopenClosedTab();
                FilePanel panel = ((FilesPane)workspace.Tabs[^1].AllPanes.Single()).View.Remote;
                window.Until(() => panel.CurrentPath == folder, "the files where they were");
                Finish(window, workspace.CloseActivePaneAsync(), "the files to close again");

                // What is saved when the window closes is where it is then, not where it was asked about last.
                Do(window, pane, "cd ..");
                bool restores = AppServices.Settings.RestoreSessions;
                AppServices.Settings.RestoreSessions = true;
                try
                {
                    window.Until(() => workspace.FoldersToAsk, "something to ask");
                    Finish(window, workspace.AskForLastFoldersAsync(), "the last question");
                    Assert.Equal(made.Result, Saved(workspace).Directory);
                    Assert.False(workspace.FoldersToAsk);
                }
                finally
                {
                    AppServices.Settings.RestoreSessions = restores;
                }
            });
        }
        finally
        {
            Finish(window, ShellSshdIntegrationTests.OutsideAsync($"rm -rf -- '{made.Result}'"), "the end of the folder");
        }
    });
}
