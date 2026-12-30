namespace SessionHopper.App.Tests;

public sealed class ProfileFilesTests
{
    [Fact]
    public async Task ExportPreviewAndSaveAreSeparateAndRunOnTheWorker()
    {
        using var world = Samples.World();
        var files = world.App.Settings.Profiles.Files;
        Assert.True(files.Begin());
        Assert.False(files.Begin());
        world.Outside.HoldWork = true;
        var export = files.Export();
        Assert.False(export.IsCompleted);
        world.Outside.Release();
        var (file, problem) = await export;
        Assert.Null(problem);
        Assert.NotNull(file);
        Assert.Contains("work (.claude-work)", file.Included);
        Assert.DoesNotContain(file.Included, line => line.StartsWith("openrouter", StringComparison.Ordinal));
        var path = world.Home(ProfileFile.Filename);
        Assert.False(File.Exists(path));
        Assert.True((await files.Save(file, path)).Worked);
        Assert.Equal(file.Data, File.ReadAllBytes(path));
        files.End();
        Assert.False(files.Busy);
    }

    [Fact]
    public async Task PreviewChoicesApplyOnceAndShowLoginAndUndo()
    {
        using var world = Samples.World();
        var page = world.App.Settings.Profiles;
        world.App.Settings.Go(page);
        world.App.Settings.WindowOpened();
        var files = page.Files;
        Assert.False(files.CanUndo);
        var input = world.Home("portable.json");
        ProfileFile.Export(new HopperConfig
        {
            Profiles =
            [
                new("work", world.Home(".claude-other"), true, label: "Office"),
                new("studio", world.Home(".claude-studio"), true) { ExtraUsage = true },
                new("reserve", world.Home(".claude-reserve"), true)
            ],
            AutoMove = true
        }, world.Env.Home).Write(input);
        var (model, problem) = await files.Import(input);
        Assert.Null(problem);
        Assert.NotNull(model);
        Assert.False(model.Settings.On);
        Assert.NotNull(model.Paid);
        Assert.False(model.Paid.On);
        Assert.Empty(model.Plan.Changes);
        Assert.Contains("'work' stays as it is.", model.Plan.Stays);
        Assert.Null(world.Stored.Profile("studio"));

        await model.Settings.Set(true);
        await model.Paid.Set(true);
        Assert.Contains("Automatic moves: off → on.", model.Plan.Changes);
        Assert.Contains(model.Plan.Adds, line => line.Contains("Paid extra usage is allowed."));
        world.Engine.Logins["studio"] = true;
        world.Engine.Logins["reserve"] = false;
        world.Outside.HoldWork = true;
        var applying = model.Import.Run();
        Assert.True(model.Working);
        Assert.False(model.Import.Enabled);
        Assert.False(model.Settings.Enabled);
        Assert.False(model.Paid.Enabled);
        await model.Import.Run();
        world.Outside.Release();
        Assert.True((await applying).Worked);
        Assert.False(model.Checking);
        Assert.NotNull(model.Result);
        Assert.Collection(model.Result.Logins,
            signIn => Assert.Equal(new("studio", ProfileImport.Login.State.SignedIn), signIn),
            signIn => Assert.Equal(new("reserve", ProfileImport.Login.State.NeedsSignIn), signIn));
        Assert.Equal(["Open in Terminal", "Copy command"], model.LoginMenu("reserve").Select(menu => menu.Title));
        Assert.Equal(["check imported login studio", "check imported login reserve"], world.Engine.Calls);
        Assert.True(world.Stored.Profile("studio")?.ExtraUsage);
        Assert.True(files.CanUndo);

        var (undo, undoProblem) = await files.PrepareUndo();
        Assert.Null(undoProblem);
        Assert.NotNull(undo);
        Assert.Contains(undo.Sentences, line => line.Contains("Remove 'studio'"));
        Assert.True((await files.Undo(undo)).Worked);
        Assert.False(files.CanUndo);
        Assert.Null(world.Stored.Profile("studio"));
        Assert.True(Directory.Exists(world.Home(".claude-studio")));
    }

    [Fact]
    public async Task RefusalNoPaidChoiceAndStalePreview()
    {
        using var world = Samples.World();
        var files = world.App.Settings.Profiles.Files;
        var input = world.Home("foreign.json");
        File.WriteAllText(input, """{"app":"AgentsMonitor","format":1}""");
        var (refused, problem) = await files.Import(input);
        Assert.Null(refused);
        Assert.Equal("This is an Agents Monitor account file. Import it in Agents Monitor.", problem);

        ProfileFile.Export(new HopperConfig { Profiles = [new("studio", world.Home(".claude-studio"), true)] }, world.Env.Home)
            .Write(input, force: true);
        var (model, _) = await files.Import(input);
        Assert.NotNull(model);
        Assert.Null(model.Paid);
        world.Store(c => c.AutoMove = true);
        Assert.False((await model.Import.Run()).Worked);
        Assert.Equal("The settings have changed since. Look again.", model.Problem);
        Assert.False(model.Working);
        Assert.False(Directory.Exists(world.Home(".claude-studio")));
    }

    [Fact]
    public async Task UndoStaysVisibleWhenTheBackupCannotBeRestored()
    {
        using var world = Samples.Empty();
        var page = world.App.Settings.Profiles;
        world.App.Settings.Go(page);
        world.App.Settings.WindowOpened();
        var path = world.Home("portable.json");
        ProfileFile.Export(new HopperConfig { Profiles = [new("work", world.Home(".claude-work"), true)] }, world.Env.Home).Write(path);
        var (preview, _) = await page.Files.Import(path);
        Assert.NotNull(preview);
        Assert.True((await preview.Import.Run()).Worked);
        world.Store(config => config.AutoMove = true);
        world.Model.Refresh();
        Assert.True(page.Files.CanUndo);
        var (undo, problem) = await page.Files.PrepareUndo();
        Assert.Null(undo);
        Assert.Contains("The settings have changed since the import.", problem);
        Assert.True(page.Files.CanUndo);
    }

    [Fact]
    public async Task UndoByTheCommandLineTurnsTheButtonOffAlsoAfterARestart()
    {
        using var world = Samples.Empty();
        var page = world.App.Settings.Profiles;
        world.App.Settings.Go(page);
        world.App.Settings.WindowOpened();
        var path = world.Home("portable.json");
        ProfileFile.Export(new HopperConfig { Profiles = [new("work", world.Home(".claude-work"), true)] }, world.Env.Home).Write(path);
        var (preview, _) = await page.Files.Import(path);
        Assert.True((await preview!.Import.Run()).Worked);
        Assert.True(page.Files.CanUndo);

        ProfileImport.UndoImport(ProfileImport.PlanUndo(world.Env)!, world.Env);
        world.Model.Refresh();
        Assert.False(page.Files.CanUndo);
        // A restarted app reads the same.
        Assert.False(ProfileImport.HasUndoBackup(world.Env.Paths));
    }

    [Fact]
    public async Task UndoReportsTheLedgerWarningAfterRestoring()
    {
        using var world = Samples.Empty();
        var files = world.App.Settings.Profiles.Files;
        var path = world.Home("portable.json");
        ProfileFile.Export(new HopperConfig { Profiles = [new("work", world.Home(".claude-work"), true)] }, world.Env.Home).Write(path);
        var (preview, _) = await files.Import(path);
        Assert.NotNull(preview);
        Assert.True((await preview.Import.Run()).Worked);
        var (undo, _) = await files.PrepareUndo();
        Assert.NotNull(undo);
        Directory.CreateDirectory(world.Env.Paths.RemovedProfiles);
        var result = await files.Undo(undo);
        Assert.True(result.Worked);
        Assert.Equal(Gateway.UnrecordedRemoval, result.Note);
        Assert.Null(world.Stored.Profile("work"));
    }

    [Fact]
    public async Task QuitWaitsForProfileFileWorkAndRefusesAnotherChange()
    {
        using var world = Samples.Empty();
        world.Outside.HoldWork = true;
        var saved = false;
        var writing = world.Model.WriteProfileFile(() => saved = true);
        Assert.True(world.Model.ProfileFileWriting);
        Assert.Equal("A profile file change is already in progress.", (await world.Model.WriteProfileFile(
            () => Assert.Fail("another write started"))).Problem);
        world.Model.Stop();
        Assert.False(world.Model.WaitForWork(TimeSpan.Zero));
        Assert.Equal("The app is quitting. Open it again to change profiles.", (await world.Model.WriteProfileFile(
            () => Assert.Fail("a write started during quit"))).Problem);
        world.Outside.Release();
        Assert.True((await writing).Worked);
        Assert.True(saved);
        Assert.True(world.Model.WaitForWork(TimeSpan.Zero));
    }
}
