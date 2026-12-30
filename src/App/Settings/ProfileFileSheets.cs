using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using PadinaDesign;
using PadinaKit;

namespace SessionHopper.App.Screens;

internal static class ProfileFileSheets
{
    private const string Filter = "JSON files (*.json)|*.json";
    internal const double Width = 480;

    internal static FrameworkElement Actions(ProfileFilesModel model)
    {
        PDFlow bar = null!;
        var export = new PDButton("Export…", () => Run(Export), "Save a portable copy of your Claude profile list", small: true);
        var import = new PDButton("Import from File…", () => Run(Import), "Preview a profile list from another computer", small: true);
        var undo = new PDButton("Undo Import…", () => Run(owner => ShowUndo(owner, model)), "Review what the latest import's undo will restore", small: true);
        bar = new PDFlow(8, export, import, undo) { HorizontalAlignment = HorizontalAlignment.Right }.Margin(4, 0, 4, 0);

        SettingLines.Watch(bar, model, () =>
        {
            bar.IsEnabled = model.Available;
            undo.Visibility = model.CanUndo ? Visibility.Visible : Visibility.Collapsed;
            undo.IsEnabled = model.CanUndo;  // off too: a script finds a hidden button
        });
        return bar;

        async void Run(Func<Window, Task> action)
        {
            if (Window.GetWindow(bar) is not { } owner || !model.Begin()) return;
            try { await action(owner); }
            finally { model.End(); }
        }

        async Task Export(Window owner)
        {
            var (file, problem) = await model.Export();
            if (!owner.IsVisible) return;
            if (file is null) { Refusal(owner, problem); return; }
            var save = false;
            Window? preview = null;
            var view = ExportView(file, () => { save = true; preview!.Close(); }, () => preview!.Close());
            preview = ProfileSheets.Sheet(owner, "Export Profiles", view, Width);
            preview.ShowDialog();
            if (!save) return;

            var panel = new SaveFileDialog { Filter = Filter, DefaultExt = ".json", FileName = ProfileFile.Filename, OverwritePrompt = true };
            if (FileWindow.Show(panel, owner)) Refusal(owner, (await model.Save(file, panel.FileName)).Problem);
        }

        async Task Import(Window owner)
        {
            var panel = new OpenFileDialog { Filter = Filter, Multiselect = false, CheckFileExists = true };
            if (!FileWindow.Show(panel, owner)) return;
            var (import, problem) = await model.Import(panel.FileName);
            if (!owner.IsVisible) return;
            if (import is null) { Refusal(owner, problem); return; }
            Window? preview = null;
            var view = ImportView(import, () => preview!.Close(), async () =>
            {
                if (await ShowUndo(preview!, model)) preview!.Close();
            });
            preview = ProfileSheets.Sheet(owner, "Import Profiles", view, Width);
            preview.Closing += (_, e) => e.Cancel = import.Working;
            preview.ShowDialog();
        }
    }

    private static void Refusal(Window owner, string? problem)
    {
        if (problem is not null && owner.IsVisible) PDWindow.Tell(owner, "Profile File", problem);
    }

    internal static FrameworkElement ExportView(ProfileFile.Exported file, Action save, Action close)
    {
        var cancel = new Press("Cancel", "Close the preview (Esc)", () => { close(); return Outcome.Done; });
        var go = new Press("Save…", "Choose where to save the file (↩)", () => { save(); return Outcome.Done; }, filled: true);
        return Sheet("Export Profiles", PD.V(12, Lines("In the file", file.Included), Lines("Not in the file", file.Omitted)), cancel, go);
    }

    internal static FrameworkElement ImportView(ImportProfilesModel model, Action close, Func<Task> undo)
    {
        var cancel = new Press("Cancel", "Close the preview (Esc)", () => { close(); return Outcome.Done; }, () => !model.Working);
        var done = new Press("Done", "Close the import result (↩ or Esc)", () => { close(); return Outcome.Done; }, filled: true);
        var undoing = false;
        var restore = new Press("Undo Import", "Review what will be restored", async () =>
        {
            undoing = true;
            model.Tell();
            try { await undo(); }
            finally { undoing = false; model.Tell(); }
            return default;
        }, () => !undoing);
        var page = new Border();
        var groups = new Border();
        var problem = SettingLines.ProblemText();
        var options = new PDGroup("", SettingLines.Line(model.Settings), model.Paid is { } paid ? SettingLines.Line(paid) : null);
        var preview = Sheet("Import Profiles", PD.V(12, groups, options), cancel, model.Import, problem);
        var signIns = new Border();
        var resultProblem = SettingLines.ProblemText();
        var result = Sheet("Import Complete", signIns, restore, done, resultProblem, escape: done);
        ProfileImport.Plan? shownPlan = null;
        ProfileImport.Result? shownResult = null;
        var shownChecking = false;
        SettingLines.Watch(page, model, () =>
        {
            cancel.Tell();
            restore.Tell();
            if (model.Result is not { } imported)
            {
                if (shownPlan != model.Plan)
                {
                    shownPlan = model.Plan;
                    groups.Child = PD.V(12, Lines("Adds", shownPlan.Adds), Lines("Changes", shownPlan.Changes),
                        Lines("Left out", shownPlan.LeftOut), Lines("Stays", shownPlan.Stays),
                        shownPlan.HasChanges || shownPlan.Refusal is not null ? null : PD.Text("Nothing to import.", PDFont.Body, wrap: true));
                }
                SettingLines.Say(problem, model.Problem ?? model.Plan.Refusal);
                page.Child ??= preview;
                return;
            }

            if (shownResult != imported || shownChecking != model.Checking)
            {
                shownResult = imported;
                shownChecking = model.Checking;
                signIns.Child = imported.Logins.Count == 0
                    ? PD.Text("Profile settings updated.", PDFont.Body, wrap: true)
                    : new PDGroup("Sign-ins", [.. imported.Logins.Select((login, i) => LoginRow(imported.Added[i], login))]);
            }
            SettingLines.Say(resultProblem, model.Problem);
            if (page.Child != result)
            {
                page.Child = result;
                result.Dispatcher.BeginInvoke(() => result.MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.First)));
            }
        });
        return page;

        PDBlock LoginRow(Profile profile, ProfileImport.Login login)
        {
            var label = PD.Text(profile.DisplayName, PDFont.Body, wrap: true);
            if (model.Checking)
                return new PDBlock(PD.Fill(label, right: PD.Text("Checking…", PDFont.Small, PDColor.SecondaryInk)));

            var signedIn = login.Status == ProfileImport.Login.State.SignedIn;
            var badge = signedIn ? new LoginBadge("Logged in", Symbol.CheckCircle, Role.Ready, null, false)
                : new LoginBadge("Log in…", null, Role.Quiet, null, true);
            var state = signedIn ? null : PD.Text(login.Status == ProfileImport.Login.State.NeedsSignIn
                ? "Needs a sign-in" : "Sign-in not checked", PDFont.Small, PDColor.SecondaryInk, wrap: true);
            return new PDBlock(PD.Fill(label, right: PD.H(8, state, ProfilesView.Login(badge, () => model.LoginMenu(login.Name), () => { }))));
        }
    }

    private static async Task<bool> ShowUndo(Window owner, ProfileFilesModel model)
    {
        var (plan, problem) = await model.PrepareUndo();
        if (!owner.IsVisible) return false;
        if (plan is null) { Refusal(owner, problem); return false; }

        Window? dialog = null;
        var working = false;
        var restored = false;
        var body = new Border();
        var note = SettingLines.ProblemText();
        var cancel = new Press("Cancel", "Keep the current settings (Esc)", () => { dialog!.Close(); return Outcome.Done; }, () => !working);
        Press undo = null!;
        undo = new Press(() => working ? "Restoring…" : "Undo Import", () => "Restore the settings from before the import (↩)",
            Restore, () => !working, filled: true);
        body.Child = Sheet("Undo the Latest Import?", Lines("", plan.Sentences)!, cancel, undo, note);
        dialog = ProfileSheets.Sheet(owner, "Undo the Latest Import?", body, Width);
        dialog.Closing += (_, e) => e.Cancel = working;
        dialog.ShowDialog();
        return restored;

        async Task<Outcome> Restore()
        {
            working = true;
            undo.Tell();
            cancel.Tell();
            Outcome outcome;
            try { outcome = await model.Undo(plan); }
            finally { working = false; }
            if (outcome.Worked)
            {
                restored = true;
                if (outcome.Note is { } warning)
                {
                    dialog!.Title = "Import Undone";
                    body.Child = UndoWarning(warning, dialog.Close);
                }
                else dialog!.Close();
            }
            else
            {
                SettingLines.Say(note, outcome.Problem);
                cancel.Tell();
                undo.Tell();
            }
            return outcome;
        }
    }

    internal static FrameworkElement UndoWarning(string warning, Action close)
    {
        var note = SettingLines.ProblemText();
        SettingLines.Say(note, warning);
        var done = new Press("Done", "Close the undo result (↩)", () => { close(); return Outcome.Done; }, filled: true);
        return Sheet("Import Undone", note, null, done, escape: done);
    }

    private static PDSetupSheet Sheet(string title, UIElement content, Press? first, Press second, UIElement? problem = null, Press? escape = null)
    {
        var go = SettingLines.Button(second, showProblem: false);
        var sheet = new PDSetupSheet(title, "", content,
            first is null ? [go] : [SettingLines.Button(first, showProblem: false), go], problem, scrolls: true);
        if (sheet.Children[^1] is ScrollViewer scroll)
        {
            scroll.Focusable = true;
            scroll.IsTabStop = true;
        }
        if (first is null) sheet.Loaded += (_, _) => go.Focus();
        ProfileSheets.Keys(sheet, () => second, () => escape ?? first);
        return sheet;
    }

    private static PDGroup? Lines(string title, IReadOnlyList<string> lines) => lines.Count == 0 ? null :
        new PDGroup(title, [.. lines.Select(line => new PDBlock(PD.Text(line, PDFont.Body, wrap: true)))]);
}
