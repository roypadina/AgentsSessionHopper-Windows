namespace SessionHopper.App;

internal sealed record GuideText(string Id, string Title, string Text, string Picture)
{
    internal static IReadOnlyList<GuideText> Tour { get; } =
    [
        new("menu-bar", "Find it in the system tray",
            "Click the tray icon for the system tray window: one row per profile with its usage and what comes next. By default, the icon shows the highest usage among active profiles as a number, and its tooltip lists their usage. Right-click for Settings and AgentsSessionHopper Guide. In the window, Ctrl+R refreshes usage, Ctrl+, opens Settings, and Esc closes it.",
            "The tray icon showing 88, its tooltip with usage for active profiles, and the system tray window with three profiles."),
        new("profiles", "One profile per Claude account",
            "Each of your own accounts gets its own Claude Code folder, logged in with Claude Code's own login. Run Setup Again… in Settings › General finds or adds them. Settings › Profiles lists them.",
            "Settings, Profiles: Personal, Work and Team, each with its folder and logged in."),
        new("profile-file", "Take your profiles with you",
            "In Settings › Profiles, choose Export… and save the list. On the other computer, choose Import from File… and review the preview. Existing settings and paid extra usage are opt-in. Sign in to each account that needs it.",
            "Settings, Profiles: Export… and Import from File… below the list."),
        new("start", "Start Claude Code with sessionhopper",
            "Open a new terminal and type sessionhopper to start a session that can move to another profile. If the command is missing, copy the full path from Settings › Command line. In PowerShell put & before the quoted path. The optional wrapper lets you start movable sessions by typing claude.",
            "A terminal: sessionhopper starts on personal at 42%, and sessionhopper -P work starts on work."),
        new("confirm", "You are asked before a move",
            "Near a profile's limit, 85% by default, a pop-up asks whether to go on with another profile. Confirm, and it moves when the turn ends. Settings › Hand-off can turn the question off. The VS Code side panel moves by itself at a limit.",
            "A card: Work is near its usage limit at 88%, with Move to Personal at turn end, Not now and Hold."),
        new("alert-styles", "Alerts as pop-ups",
            "Alerts pop up at the top of the screen. Moved, warm-up and test alerts close on their own after 12 seconds. Point at or click a small pop-up to open it. Two or more alerts at once arrive as one group. Settings › Alerts › Pop-up Style picks a style for each case.",
            "The defaults: a move as a Handoff, warm-up as an Island, and paid usage as a Capsule."),
        new("full", "When a plan is full",
            "At 97%, by default, the plan counts as full. The session moves on, uses the account's extra usage if you allow it, or ends at turn end and waits for the reset. Settings › Extra Usage sets which accounts may use extra usage.",
            "Settings, Extra Usage: Work allowed at priority 5, and the order of use with three plans, then Work's extra usage."),
        new("sessions", "Move, hold or pause by hand",
            "Each profile's row has a menu of its sessions. Move one to another profile at turn end, or Hold it. Right-click a row to pause that profile. The ⋯ menu moves all sessions together.",
            "Work's sessions menu: Move All 2 To, and a session's menu with Move to Personal, Move to Team and Hold."),
    ];
}
