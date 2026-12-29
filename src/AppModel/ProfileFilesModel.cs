namespace SessionHopper.App;

/// <summary>File operations for the Profiles page. File dialogs are supplied by the window.</summary>
public sealed class ProfileFilesModel : Observable
{
    private readonly AppModel app;
    internal ProfileFilesModel(AppModel app) => this.app = app;

    public bool Busy { get; private set; }
    public bool CanUndo => app.CanUndoProfileFile;
    public bool Available => !Busy && !app.ProfileFileWriting;

    internal bool Begin()
    {
        if (!Available) return false;
        Busy = true;
        Tell();
        return true;
    }

    internal void End()
    {
        Busy = false;
        Tell();
    }

    internal Task<(ProfileFile.Exported? Value, string? Problem)> Export() => Read(() => ProfileFile.Export(app.Env));

    internal Task<(ImportProfilesModel? Value, string? Problem)> Import(string path) => Read(() =>
    {
        var file = ProfileFile.Read(path);
        var source = ProfileImport.SnapshotOf(app.Env.Paths);
        return new ImportProfilesModel(app, file, source, ProfileImport.FactsFor(file, source, app.Env));
    });

    internal Task<(ProfileImport.Undo? Value, string? Problem)> PrepareUndo() => Read(() =>
        ProfileImport.PlanUndo(app.Env) ?? throw new HopperException("There is no profile import to undo."));

    internal Task<Outcome> Save(ProfileFile.Exported file, string path) =>
        app.Long(() => { file.Write(path, force: true); return ""; }, (_, problem) => problem, changes: true);

    internal Task<Outcome> Undo(ProfileImport.Undo plan)
    {
        string? note = null;
        return app.WriteProfileFile(() => note = ProfileImport.UndoImport(plan, app.Env), () => note);
    }

    private async Task<(T? Value, string? Problem)> Read<T>(Func<T> job) where T : class
    {
        T? value = null;
        var outcome = await app.Long(job, (answer, problem) => { value = answer; return problem; });
        return (value, outcome.Problem);
    }
}

public sealed class ImportProfilesModel : Observable
{
    private readonly AppModel app;
    private readonly ProfileFile file;
    private readonly ProfileImport.Snapshot source;
    private readonly ProfileImport.Facts facts;
    private ProfileImport.Choices choices = new();

    internal ImportProfilesModel(AppModel app, ProfileFile file, ProfileImport.Snapshot source, ProfileImport.Facts facts)
    {
        (this.app, this.file, this.source, this.facts) = (app, file, source, facts);
        Plan = MakePlan();
        Settings = new("Take over the settings too", () => choices.Settings, on => Choose(choices with { Settings = on }))
        { EnabledWhen = () => !Working };
        Paid = Plan.HasPaidUse
            ? new ToggleLine("Allow paid extra usage as in the file", () => choices.AllowPaid, on => Choose(choices with { AllowPaid = on }))
                { EnabledWhen = () => !Working }
            : null;
        Import = new(() => Working ? "Importing…" : "Import", () => "Apply these changes (↩)", Apply,
            () => !Working && !app.ProfileFileWriting && Result is null && Plan.HasChanges, filled: true);
    }

    public ProfileImport.Plan Plan { get; private set; }
    public ToggleLine Settings { get; }
    public ToggleLine? Paid { get; }
    public Press Import { get; }
    public bool Working { get; private set; }
    public bool Checking { get; private set; }
    public string? Problem { get; private set; }
    public ProfileImport.Result? Result { get; private set; }

    public IReadOnlyList<MenuEntry> LoginMenu(string name) => LoginMenus.Of(app, name, task => _ = Say(task));

    private ProfileImport.Plan MakePlan() => ProfileImport.MakePlan(file, source, facts, app.Env, choices);

    private Task<Outcome> Choose(ProfileImport.Choices next)
    {
        if (Working || Result is not null) return Outcome.Done;
        choices = next;
        Plan = MakePlan();
        Problem = null;
        Tell();
        return Outcome.Done;
    }

    private async Task<Outcome> Apply()
    {
        var plan = Plan;
        Working = true;
        Problem = null;
        Tell();
        ProfileImport.Result? result = null;
        var outcome = await app.WriteProfileFile(() => result = ProfileImport.Apply(plan, app.Env));
        (Result, Problem, Working, Checking) = (result, outcome.Problem, false, result?.Logins.Count > 0);
        if (result is not null) app.RememberImportedLogins(result);
        Tell();
        if (Checking && result is not null)
        {
            _ = await app.Long(() => ProfileImport.CheckLogins(result, app.Env, app.Engine.ImportedLogin), (checkedResult, _) =>
            {
                if (checkedResult is not null)
                {
                    Result = checkedResult;
                    app.RememberImportedLogins(checkedResult);
                }
                Checking = false;
                Tell();
                return null;
            });
        }
        return outcome;
    }

    private async Task Say(Task<Outcome> task)
    {
        Problem = (await task).Problem;
        Tell();
    }

    internal override void Tell()
    {
        Settings.Tell();
        Paid?.Tell();
        Import.Tell();
        base.Tell();
    }
}
