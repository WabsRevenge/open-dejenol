using System.Reflection;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Mordor.App;
using Mordor.Core;

/// <summary>
/// The owner, 2026-11-28, on a screenshot of the Automap dragged to about 731x825 (Light, a 30x30
/// level, the map enlarged about 1.5 times): a band of grey some 40 pixels tall between the level
/// row and the map, and the column numbers along the bottom cut off at the bottom edge. The
/// enlarged map was centred down its picture, so the height the width-limited zoom left over went
/// mostly above it; and the column numbers' strip under picMaze was a fixed 13 map pixels, shorter
/// than a line of the form's bold text, so the box that scales them with the map (a Viewbox, which
/// clips to itself) cut their bottoms off.
///
/// Here, for the default size, the owner's shape, wide, tall and big windows, in Light and Dark and
/// in a larger Options font: the column numbers are whole inside the map's box and inside the
/// picture, and the map's top is right under the level row. With a directory given (the
/// <c>--automap-shots</c> argument) the window is saved there as a PNG for each case, to look at.
/// </summary>
static class AutomapPlaceCheck
{
    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    private static int _failed;

    private static void Check(string what, object? got, object? want)
    {
        bool ok = Equals(got, want);
        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")}  {what}{(ok ? "" : $": got {got}, want {want}")}");
        if (!ok) _failed++;
    }

    private static void Pump()
    {
        for (int i = 0; i < 6; i++) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
    }

    /// <summary>The window shapes, outside size: the table's default, the owner's, and the far ones.</summary>
    private static readonly (string Name, double W, double H)[] Shapes =
    {
        ("default", 458, 493),
        ("owner", 731, 825),
        ("past-default", 560, 600),
        ("wide", 1400, 700),
        ("tall", 700, 1300),
        ("big", 1300, 1050),
    };

    public static int Run(string game, string? shots = null)
    {
        Console.WriteLine("\nthe enlarged Automap sits under its level row, its column numbers whole (2026-11-28):");
        _failed = 0;
        var floors = MdrLoader.LoadDungeon(GameFiles.DataFile(game, "MDATA11.MDR"));
        int width = floors[0].Width;
        var map = new SharedMap();
        // a block of level 1 walked, so a picture has something on it
        var walked = new List<(int, int)>();
        for (int x = 0; x < Math.Min((int)width, 12); x++)
        for (int y = 0; y < Math.Min((int)floors[0].Height, 10); y++) walked.Add((x, y));
        map.Merge(1, walked, width);

        var app = typeof(App).Assembly;
        var uiFonts = app.GetType("Mordor.App.UiFonts")!;
        var optionsWas = (GameOptions)uiFonts.GetProperty("Options", Any)!.GetValue(null)!;
        void UseFonts(GameOptions o) => uiFonts.GetMethod("Use", Any)!.Invoke(null, new object[] { o });
        var theme = app.GetType("Mordor.App.ThemeSelection")!;
        var choice = theme.GetNestedType("Choice", Any)!;
        var choiceField = theme.GetField("_choice", Any)!;
        object themeWas = choiceField.GetValue(null)!;
        void Theme(string c) { choiceField.SetValue(null, Enum.Parse(choice, c)); theme.GetMethod("Apply", Any)!.Invoke(null, null); Pump(); }

        var runs = new (string Tag, string Theme, GameOptions Fonts)[]
        {
            ("light", "Light", new GameOptions()),
            ("dark", "Dark", new GameOptions()),
            // the form's MS Sans Serif ("NonPro") at 14 points: its bold line is half as tall again
            ("light-bigfont", "Light", new GameOptions { NonProportionalSize = 14 }),
        };
        try
        {
            foreach (var run in runs)
            {
                UseFonts(run.Fonts);
                Theme(run.Theme);
                var host = new MdiHost();
                var top = new Window { Width = 1600, Height = 1400, Content = host };
                top.Show();
                Pump();
                try
                {
                    var frame = new MdiFrame(host);
                    var child = frame.Adopt(GameWindow.Automap, "Automap", null);
                    var win = new AutomapWindow(floors, map, 3, (1, 9, 11, Facing.North), lost: false, autoChangeLevel: true);
                    AutomapWindow.WireMouse(child, () => win);
                    // the blink and the settling held off the clock (see Program.cs)
                    foreach (var t in new[] { "_settle", "_blinker" })
                        ((DispatcherTimer)typeof(AutomapWindow).GetField(t, Any)!.GetValue(win)!).Interval = TimeSpan.FromDays(1);
                    win.PutInto(child);
                    foreach (var (name, w, h) in Shapes)
                        Shape($"{run.Tag}, {name} {w}x{h}", win, child, top, w, h,
                              shots == null ? null : Path.Combine(shots, $"automap-{run.Tag}-{name}-{w}x{h}.png"));
                }
                finally { top.Close(); Pump(); }
            }
        }
        finally
        {
            UseFonts(optionsWas);
            choiceField.SetValue(null, themeWas);
            theme.GetMethod("Apply", Any)!.Invoke(null, null);
            Pump();
        }
        return _failed;
    }

    private static void Shape(string what, AutomapWindow win, MdiChild child, Window top, double w, double h, string? png)
    {
        T Field<T>(string name) => (T)typeof(AutomapWindow).GetField(name, Any)!.GetValue(win)!;
        T Named<T>(string name) where T : Control => child.Body!.GetVisualDescendants().OfType<T>().First(c => c.Name == name);
        void Settle() { typeof(AutomapWindow).GetMethod("Settled", Any)!.Invoke(win, null); Pump(); }

        Settle(); child.PlaceAt(new Rect(10, 10, w, h)); Pump(); Settle();
        var clip = Named<Canvas>("MapClip");
        var box = Named<Viewbox>("MapBox");
        var image = Named<Image>("MapImage");
        var row = Named<Grid>("LevelRow");
        double zoom = Field<double>("_zoom");
        var numbers = Field<List<TextBlock>>("_columnNumbers");

        Check($"{what}: the column numbers are shown", numbers.Count > 0 && numbers.All(t => t.IsVisible), true);
        // each number's whole line, in the picture's own coordinates: the Viewbox clips to itself, and
        // the picture to itself
        double lowest = numbers.Max(t => t.TranslatePoint(new Point(0, t.Bounds.Height), clip)!.Value.Y);
        double boxBottom = Canvas.GetTop(box) + box.Bounds.Height;
        Check($"{what}: the column numbers whole inside the map's box (their foot {lowest:0.#}, the box's {boxBottom:0.#})",
              lowest <= boxBottom + 1e-6, true);
        // and the last one's right-hand end, which a larger font had run past the box's edge
        double rightmost = numbers.Max(t => t.TranslatePoint(new Point(t.Bounds.Width, 0), clip)!.Value.X);
        double boxRight = Canvas.GetLeft(box) + box.Bounds.Width;
        Check($"{what}: the last column number whole inside the map's box (its end {rightmost:0.#}, the box's {boxRight:0.#})",
              rightmost <= boxRight + 1e-6, true);
        // the picture holds them whenever it is tall enough for the map with its numbers: always once
        // enlarged. Below that - a full size form whose picture is shorter than the map, as the default
        // 458x493 is - the map is at its own size at the top, as modAdjustMap has it (493), and runs
        // past the picture's foot, numbers and all
        if (box.Bounds.Height <= clip.Bounds.Height + 1e-6)
            Check($"{what}: and inside the picture (its foot {clip.Bounds.Height:0.#})", lowest <= clip.Bounds.Height + 1e-6, true);
        else
            Console.WriteLine($"  note  {what}: the picture ({clip.Bounds.Height:0.#}) is shorter than the map with its numbers ({box.Bounds.Height:0.#}), not enlarged");
        // and below picMaze, not over it
        double highest = numbers.Min(t => t.TranslatePoint(default, clip)!.Value.Y);
        double mapBottom = image.TranslatePoint(new Point(0, image.Bounds.Height), clip)!.Value.Y;
        Check($"{what}: the column numbers below the map", highest >= mapBottom - 1e-6, true);
        // the map's top right under the level row: the row's 3-pixel margin, and a device pixel's snap
        double gap = image.TranslatePoint(default, row)!.Value.Y - row.Bounds.Height;
        Check($"{what}: the map's top right under the level row ({gap:0.#} below it)", gap >= 0 && gap <= 4, true);
        if (zoom > 1)
        {
            // still centred across, its row numbers at its left (AutomapLayout.Centred), and the spare
            // height all below the column numbers
            double rs = top.RenderScaling;
            Check($"{what}: enlarged ({zoom:0.###}x), the map itself centred across",
                  Canvas.GetLeft(box), AutomapLayout.Centred(clip.Bounds.Width, box.Width, Field<int>("GutterLeft") * zoom, Field<int>("GutterRight") * zoom, rs));
            Check($"{what}: and the spare height ({clip.Bounds.Height - boxBottom:0.#}) below the numbers", Canvas.GetTop(box), 0d);
        }
        // a point in the middle of the square you stand on, where it is drawn, comes back as that
        // square through the pointer's own arithmetic (AutomapLayout.ToMap, as OnPicMaze and SquareAt)
        {
            int levelH = Field<int>("_mazeH") / AutomapLayout.Pitch, gutter = Field<int>("GutterLeft");
            var p = image.TranslatePoint(new Point((9 * AutomapLayout.Pitch + 7.5) * zoom, ((levelH - 1 - 11) * AutomapLayout.Pitch + 7.5) * zoom), clip)!.Value;
            var (mx, my) = AutomapLayout.ToMap(p.X, p.Y, Field<double>("_mazeLeft"), Field<double>("_mazeTop"), zoom);
            Check($"{what}: a point on the square you stand on is that square",
                  (AutomapLayout.OnMaze(mx, my, gutter, Field<int>("_mazeW"), Field<int>("_mazeH")),
                   AutomapLayout.SquareAt(mx - gutter, my, levelH, levelH)), (true, (9, 11)));
        }
        if (png != null) Save(top, child, png);
    }

    /// <summary>The child window as drawn, cut out of the headless window's frame.</summary>
    private static void Save(Window top, MdiChild child, string path)
    {
        using var frame = top.CaptureRenderedFrame();
        if (frame == null) return;
        var at = child.TranslatePoint(default, top)!.Value;
        double rs = top.RenderScaling;
        int x0 = (int)Math.Round(at.X * rs), y0 = (int)Math.Round(at.Y * rs);
        int cw = (int)Math.Round(child.Bounds.Width * rs), ch = (int)Math.Round(child.Bounds.Height * rs);
        cw = Math.Min(cw, frame.PixelSize.Width - x0);
        ch = Math.Min(ch, frame.PixelSize.Height - y0);
        if (cw <= 0 || ch <= 0) return;
        using var src = frame.Lock();
        using var cut = new WriteableBitmap(new PixelSize(cw, ch), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        using (var dst = cut.Lock())
        {
            var line = new byte[cw * 4];
            for (int y = 0; y < ch; y++)
            {
                Marshal.Copy(src.Address + (y0 + y) * src.RowBytes + x0 * 4, line, 0, line.Length);
                Marshal.Copy(line, 0, dst.Address + y * dst.RowBytes, line.Length);
            }
        }
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        cut.Save(path, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
    }
}
