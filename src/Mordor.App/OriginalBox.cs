using System.Collections.Generic;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Mordor.App;

/// <summary>
/// The original's <c>MsgBox</c>: a titled box with one line of text and OK, or Yes and No. The city
/// and the dungeon windows have their own copies (Tell / Confirm); this one is for the windows
/// that had none.
/// </summary>
public static class OriginalBox
{
    /// <summary><c>MsgBox text, 64, title</c>.</summary>
    public static System.Threading.Tasks.Task Tell(Window owner, string title, string text) =>
        Show(owner, title, text, yesNo: false);

    /// <summary><c>MsgBox(text, 36, title) = 6</c>: true for Yes.</summary>
    public static System.Threading.Tasks.Task<bool> YesNo(Window owner, string title, string text) =>
        Show(owner, title, text, yesNo: true);

    /// <summary>
    /// Yes and No with No as the default button: MB_DEFBUTTON2 (256) is in the style. fn0662's and
    /// the Options window's <c>mc0208 &amp; mc020A</c> are 32 and 4 joined with VB's string
    /// operator, "324", which is 256 + 64 + 4 - so not the question mark meant, but No first.
    /// </summary>
    public static System.Threading.Tasks.Task<bool> YesNoDefaultNo(Window owner, string title, string text) =>
        Show(owner, title, text, yesNo: true, defaultNo: true);

    /// <summary>
    /// The port's own question in this box's look, with buttons captioned <paramref name="yes"/>
    /// (the default) and <paramref name="no"/> (Escape): true for the first. The update offer's
    /// "Update now" and "Later" (<see cref="Updates"/>).
    /// </summary>
    public static System.Threading.Tasks.Task<bool> Ask(Window owner, string title, string text, string yes, string no) =>
        Show(owner, title, text, yesNo: true, yesText: yes, noText: no);

    /// <summary>
    /// The port's own: OK and a long text, formatted - bold, italic, bullets - in a box that scrolls,
    /// whose text can be selected and copied (Ctrl+C, or Copy and Select All on the right button),
    /// wider than a MsgBox: the title's "What's new" box (<see cref="Mordor.Core.ReleaseNotes"/>).
    /// </summary>
    public static System.Threading.Tasks.Task Notes(Window owner, string title, IReadOnlyList<IReadOnlyList<Mordor.Core.ReleaseNotes.Span>> lines) =>
        Show(owner, title, "", yesNo: false, rich: NotesBody(lines));

    /// <summary>The "What's new" text: one selectable block of runs, a line break after each line, in a framed box that scrolls.</summary>
    public static Control NotesBody(IReadOnlyList<IReadOnlyList<Mordor.Core.ReleaseNotes.Span>> lines)
    {
        var block = new SelectableTextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Palette.Text, Name = "NotesText" };
        var inlines = new Avalonia.Controls.Documents.InlineCollection();
        for (int i = 0; i < lines.Count; i++)
        {
            foreach (var s in lines[i])
                inlines.Add(new Avalonia.Controls.Documents.Run(s.Text)
                {
                    FontWeight = s.Bold ? FontWeight.Bold : FontWeight.Normal,
                    FontStyle = s.Italic ? FontStyle.Italic : FontStyle.Normal,
                });
            if (i < lines.Count - 1) inlines.Add(new Avalonia.Controls.Documents.LineBreak());
        }
        block.Inlines = inlines;
        var copy = new MenuItem { Header = "_Copy" };
        copy.Click += (_, _) => block.Copy();
        var all = new MenuItem { Header = "Select _All" };
        all.Click += (_, _) => block.SelectAll();
        block.ContextMenu = new ContextMenu { Items = { copy, all } };
        return new Border
        {
            Background = Palette.List,
            BorderBrush = Palette.Shadow,
            BorderThickness = new Avalonia.Thickness(1),
            Padding = new Avalonia.Thickness(8, 6),
            Child = new ScrollViewer { MaxHeight = 440, Content = block, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled },
        };
    }

    /// <summary>
    /// The port's own, for a mod's question at the main menu (<see cref="Mordor.Modding.MainMenuContext.Ask"/>):
    /// this box's look with a button for each caption, the first the default and the last the one
    /// Escape presses. The index of the button pressed, or -1 when the box closed another way.
    /// </summary>
    public static async System.Threading.Tasks.Task<int> Choose(Window owner, string title, string text,
                                                                System.Collections.Generic.IReadOnlyList<string> captions)
    {
        if (!CanOwn(owner) || captions.Count == 0) return -1;
        int chosen = -1;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var win = new Window
        {
            Title = title,
            Width = 460, SizeToContent = SizeToContent.Height,
            Background = Palette.Window,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        UiFonts.MessageBox(win);
        Button? first = null;
        for (int i = 0; i < captions.Count; i++)
        {
            int at = i;
            var b = new Button { Content = captions[i], IsDefault = i == 0, IsCancel = i == captions.Count - 1 };
            b.Click += (_, _) => { chosen = at; win.Close(); };
            buttons.Children.Add(b);
            first ??= b;
        }
        win.Opened += (_, _) => first?.Focus();
        win.Content = new Border
        {
            Padding = new Avalonia.Thickness(14),
            Child = new StackPanel
            {
                Spacing = 12,
                Children =
                {
                    new TextBlock { Text = text, Foreground = Palette.Text, TextWrapping = TextWrapping.Wrap },
                    buttons,
                },
            },
        };
        await ShowOver(win, owner);
        return chosen;
    }

    /// <summary>
    /// MDIForm_QueryUnload's first test (FRMMAIN.BAS:171-175): an UnloadMode of 0 - the frame's
    /// close box, its system menu or Alt+F4 - is refused with "Please use the Mordor EXIT buttons to
    /// leave the game." (MsgBox 64, "Exit Mordor"), and nothing else happens. frmMain is the one
    /// frame the menu, the city and the dungeon all sit in, so the port puts this on each of the
    /// windows that stand in for it. A Close() from the game's own Exit buttons is programmatic and
    /// passes, as <c>Unload frmMain</c> (UnloadMode 1) does.
    ///
    /// Any other UnloadMode - Windows ending the session among them - goes on through the rest of
    /// MDIForm_QueryUnload (FRMMAIN.BAS:176-192): nothing once the program is already ending
    /// (gv1D06); otherwise, with no monsters in the area, or dead, or in town, "Exit Mordor?"
    /// (MsgBox 36, "EXIT"), whose Yes runs sub16CC while a game is on (gv1B52) and then
    /// mdrEndProgram, and whose No cancels; with monsters there, a Beep and "Cannot exit while
    /// monsters are in the area!", and the close is cancelled. <paramref name="queryEnd"/> is that
    /// part for the screen that is up; it answers whether the program may end. The port had let
    /// a session end take the program down without a word.
    ///
    /// <paramref name="closeBoxAsks"/>, when it answers true, takes the close box past the refusal
    /// to <paramref name="queryEnd"/> as well, and a Yes ends the program as the menu's Exit does:
    /// the shareware's menu (<see cref="Mordor.Core.LimitedVersion.CloseBoxAsksToExit"/>).
    /// </summary>
    public static void RefuseCloseBox(Window w, System.Func<System.Threading.Tasks.Task<bool>>? queryEnd = null,
                                      System.Func<bool>? closeBoxAsks = null)
    {
        if (queryEnd != null)
        {
            w.Opened += (_, _) => Frames.Add((w, queryEnd));
            w.Closed += (_, _) => Frames.RemoveAll(f => f.Window == w);
        }
        bool showing = false;
        w.Closing += async (_, e) =>
        {
            if (e.IsProgrammatic || Ending) return;          // "If gv1D06 = True Then Exit Sub" (176)
            if (e.CloseReason == WindowCloseReason.OSShutdown)
            {
                e.Cancel = true;
                await EndSession();
                return;
            }
            if (e.CloseReason != WindowCloseReason.WindowClosing) return;
            e.Cancel = true;
            if (showing) return;
            showing = true;
            try
            {
                if (queryEnd != null && closeBoxAsks?.Invoke() == true)
                {
                    // no refusal: the rest of QueryUnload's question, and on a Yes the program ends
                    // as the menu's Exit ends it - MDIForm_Unload's box, which says nothing in the
                    // limited build, then the frame closed
                    if (await queryEnd()) { await ThankYou(w); Mordor.Core.SaveJournal.Closed("the close box, then Yes to Exit"); w.Close(); }
                }
                else await Tell(w, "Exit Mordor", "Please use the Mordor EXIT buttons to leave the game.");
            }
            finally { showing = false; }
        };
    }

    /// <summary><c>gv1D06</c>: set by mdrEndProgram as the program ends (MAINMOD.BAS:929).</summary>
    public static bool Ending { get; private set; }

    /// <summary>
    /// Alt+F4: the system's request to close the frame, which the frame's QueryUnload answers
    /// (FRMMAIN.BAS:171-175). A key handler must let it go by rather than read it as F4.
    /// </summary>
    public static bool IsCloseChord(Avalonia.Input.KeyEventArgs e) =>
        e.Key == Avalonia.Input.Key.F4 && e.KeyModifiers.HasFlag(Avalonia.Input.KeyModifiers.Alt);

    /// <summary>
    /// A screen drawn inside another window's frame - the dungeon inside the city's - whose own
    /// question a session end asks while it is there, over that frame. The frame's own close box
    /// is already refused by the frame.
    /// </summary>
    public static void HostFrame(Window frame, System.Func<System.Threading.Tasks.Task<bool>> queryEnd) =>
        Frames.Add((frame, queryEnd));

    /// <summary>
    /// Whether a session end will be put to a game screen's MDIForm_QueryUnload question first
    /// (FRMMAIN.BAS:176-192), which may yet keep the game - and so the help - running.
    /// </summary>
    public static bool SessionEndWillAsk => !Ending && Frames.Count > 0;

    /// <summary>The screen has left the frame; the frame's own question is asked again.</summary>
    public static void UnhostFrame(System.Func<System.Threading.Tasks.Task<bool>> queryEnd) =>
        Frames.RemoveAll(f => f.Query == queryEnd);

    /// <summary>The screens that are up, oldest first, each with its part of MDIForm_QueryUnload.</summary>
    private static readonly System.Collections.Generic.List<(Window Window, System.Func<System.Threading.Tasks.Task<bool>> Query)> Frames = new();

    private static bool _asking;

    /// <summary>
    /// A session end: the screen in front asks, and a Yes ends the program - mdrEndProgram, then
    /// MDIForm_Unload's farewell box (FRMMAIN.BAS:237-248), as the menu's Exit has it.
    /// </summary>
    private static async System.Threading.Tasks.Task EndSession()
    {
        if (_asking || Frames.Count == 0) return;
        _asking = true;
        try
        {
            var (owner, query) = Frames[^1];
            if (!await query()) return;
            Ending = true;
            // mdrEndProgram's WinHelp HELP_QUIT (MAINMOD.BAS:938), only after the Yes: a No or
            // "Cannot exit while monsters are in the area!" leaves the help up with the game
            HelpWindow.CloseAll();
            await ThankYou(owner);
            Mordor.Core.SaveJournal.Closed("the system ended the session (a logout or a shutdown)");
            if (Avalonia.Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime life)
                life.Shutdown();
        }
        finally { _asking = false; }
    }

    /// <summary>
    /// MDIForm_Unload's box (FRMMAIN.BAS:241-248): MsgBox 64, titled gc0192 + " " + gc0186,
    /// "Mordor 1.1" (MAIN.TXT:33-35). Only "If m009C = False" (240): the limited build, played on
    /// the shareware's data (<see cref="Mordor.Core.LimitedVersion"/>), says nothing on the way out.
    /// </summary>
    public static System.Threading.Tasks.Task ThankYou(Window owner) =>
        !Mordor.Core.LimitedVersion.SaysGoodbye ? System.Threading.Tasks.Task.CompletedTask :
        Tell(owner, "Mordor 1.1",
            "THANK YOU FOR PLAYING MORDOR!\n\n"
            + "If you know someone who would enjoy playing Mordor, please feel free to give them a copy of "
            + "the shareware release of Mordor, which is included on the Mordor CD-ROM.\n"
            + "You can also find the shareware version of Mordor on many FTP sites, Compuserve, the Microsoft Network, and many other locations (see MORDOR.WRI for more information on distributing the Shareware version).\n\n"
            + "Happy Adventuring!\n\n"
            + "Please report any illegal distribution of the commercial version to the SPA at (800) 388-PIR8 or TDA at (800) 624-2101.");

    /// <summary>
    /// Whether a dialog can still be put over <paramref name="owner"/>: it is up, and not closed or
    /// closing. A box awaited after another from an async handler - the menu's Public Version box
    /// and then its Welcome box, say - comes back when the program shuts down under it, the first
    /// box closed with its owner. Put over the closed owner, ShowDialog throws "Cannot show a window
    /// with a closed owner", and from an async void handler that ends the process; put over an
    /// owner still closing (the owner closes its dialogs before itself, and the await can come back
    /// in between), the next box is left up with no owner, keeping the program alive.
    /// </summary>
    public static bool CanOwn(Window? owner) => owner != null && owner.IsVisible && !Going.Contains(owner);

    /// <summary>Owners whose dialog was closed by their own closing or the program's end, until they are closed.</summary>
    private static readonly System.Collections.Generic.HashSet<Window> Going = new();

    /// <summary>
    /// <c>win.ShowDialog(owner)</c>, unless the owner has closed or is closing (<see cref="CanOwn"/>):
    /// then the dialog is not shown and the task is done at once, as if it had been dismissed.
    /// </summary>
    public static async System.Threading.Tasks.Task ShowOver(Window win, Window owner)
    {
        if (!CanOwn(owner)) return;
        // a dialog asked to close by anything but itself - its owner closing (OwnerWindowClosing),
        // the program or the session ending - and then closed: its owner is on its way out too.
        // A close the owner's own Closing cancels never closes the dialog, so marks nothing.
        WindowCloseReason reason = WindowCloseReason.WindowClosing;
        win.Closing += (_, e) => reason = e.CloseReason;
        win.Closed += (_, _) =>
        {
            if (reason == WindowCloseReason.WindowClosing || !owner.IsVisible || !Going.Add(owner)) return;
            owner.Closed += (_, _) => Going.Remove(owner);
        };
        try { await win.ShowDialog(owner); }
        // the owner went between the test and the call
        catch (System.InvalidOperationException) when (!CanOwn(owner)) { }
    }

    private static async System.Threading.Tasks.Task<bool> Show(Window owner, string title, string text, bool yesNo, bool defaultNo = false,
                                                                         string yesText = "Yes", string noText = "No", Control? rich = null)
    {
        if (!CanOwn(owner)) return false;
        bool yes = false;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var win = new Window
        {
            Title = title,
            Width = rich != null ? 560 : 420, SizeToContent = SizeToContent.Height,
            Background = Palette.Window,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        // Windows' message font, as MsgBox's text is, whatever the Options fonts and the owner's face
        UiFonts.MessageBox(win);
        if (yesNo)
        {
            var y = new Button { Content = yesText, IsDefault = !defaultNo };
            var n = new Button { Content = noText, IsCancel = true, IsDefault = defaultNo };
            y.Click += (_, _) => { yes = true; win.Close(); };
            n.Click += (_, _) => win.Close();
            buttons.Children.Add(y); buttons.Children.Add(n);
            win.Opened += (_, _) => { if (defaultNo) n.Focus(); else y.Focus(); };
        }
        else
        {
            var ok = new Button { Content = "OK", IsDefault = true, IsCancel = true };
            ok.Click += (_, _) => win.Close();
            buttons.Children.Add(ok);
            win.Opened += (_, _) => ok.Focus();
        }
        // a long text comes formatted, in its own box (Notes); a MsgBox's is one plain block
        Control body = rich ?? new TextBlock { Text = text, Foreground = Palette.Text, TextWrapping = TextWrapping.Wrap };
        win.Content = new Border
        {
            Padding = new Avalonia.Thickness(14),
            Child = new StackPanel
            {
                Spacing = 12,
                Children =
                {
                    body,
                    buttons,
                },
            },
        };
        await ShowOver(win, owner);
        return yes;
    }
}
