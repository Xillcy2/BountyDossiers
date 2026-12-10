using System.Numerics;
using System.Text.Json;
using BountyDossiers.Core;
using BountyDossiers.Game;
using BountyDossiers.Ui;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.Ui;
using Meitou.Game.Ui;

namespace BountyDossiersCheck;

/// <summary>Step 4 of M2 (m2/rules-offline.md): the real layout, arranged by the game's own screen host with the game's own skins.</summary>
static class WindowCheck
{
    sealed record Out(string Page, string Screen, bool Full, float Scale, IReadOnlyList<OutControl> Controls);
    sealed record OutControl(string Name, string Type, float X, float Y, float W, float H, float Tx, float Ty, float Tw, float Th, string Text, string Font, string Align, bool Wrap,
        bool Scrolls, string Image, string Colour, string TextColour, bool Enabled);

    internal static void Run(string json)
    {
        var install = GameInstall.Locate()!;
        var db = GameDatabase.Load(LoadOrder.FromInstall(install));
        var catalog = Catalog.Build(db);
        string gui = Path.Combine(install.DataDirectory, "gui");
        var files = Directory.EnumerateFiles(gui, "*", SearchOption.AllDirectories).GroupBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key!, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var resources = MyGuiResources.Load("kenshi_init.xml", n => files.GetValueOrDefault(Path.GetFileName(n)), "kenshi_fonts.xml");
        var layout = MyGuiReader.ParseLayout(PosterLayout.Xml());

        // The longest real values of this mod list.
        string Longest(FcsRecordType type) => db.OfType(type).Select(r => r.Name).MaxBy(n => n.Length) ?? "";
        List<string> Long(FcsRecordType type, int count) => [.. db.OfType(type).Select(r => r.Name).Distinct().OrderByDescending(n => n.Length).Take(count)];
        string text = catalog.Posters.Values.Select(p => db.Find(p.Id)!.GetString("description")).MaxBy(t => t.Length)!;
        string name = catalog.Posters.Values.Select(p => p.Name).MaxBy(n => n.Length)!;
        var payers = Long(FcsRecordType.Faction, 5).Select((n, i) => new Payer(n, 99_000 + i, 150_000 + i)).ToList();
        Console.WriteLine($"longest: poster text {text.Length}, poster name {name.Length} ({name}), faction {payers[0].Name.Length}, worn {Longest(FcsRecordType.Armour).Length}, weapon {Longest(FcsRecordType.Weapon).Length}");
        Stat[] ranges = [.. Enumerable.Repeat(new Stat(88, 100), 6)];
        var nothing = new PageFacts
        {
            Name = name, Target = true, Standing = Standing.Seen, Reward = new Reward(BountyNow.Active, payers, true), Text = text, Next = Part.Location, Price = 150_000, Figure = true, Hours = 99999 * 24,
        };
        var full = nothing with
        {
            Place = new KnownPlace(LeadKind.Roams, 0, Long(FcsRecordType.BiomeGroup, 9)), Fight = new KnownFight(0, ranges, Long(FcsRecordType.Weapon, 9), false, true, Against.FarStronger),
            Looks = new KnownLooks(0, Longest(FcsRecordType.Race), true, Long(FcsRecordType.Armour, 9), true), Next = null, Button = Refusal.NothingMore, Pulse = true,
        };
        var pages = new List<(string Name, PageFacts Facts)>
        {
            ("nothing known", nothing), ("place known", nothing with { Place = new KnownPlace(LeadKind.Home, 0, Long(FcsRecordType.Town, 4)), Next = Part.Strength }), ("everything", full),
            ("raids", nothing with { Standing = Standing.Raids, Place = new KnownPlace(LeadKind.Raids, 0, [payers[0].Name]), Next = Part.Strength }),
            ("cold case", new PageFacts { Name = name, Target = false, Text = text }),
            ("closed", nothing with { Standing = Standing.Closed, Why = ClosedWhy.Caged, Found = true, Button = Refusal.NotForSale }),
            ("dead, all known", full with { Standing = Standing.Closed, Why = ClosedWhy.Dead }), ("with you", nothing with { Standing = Standing.Closed, Why = ClosedWhy.Yours, Figure = false }),
            ("no bounty", full with { Standing = Standing.NoBounty }), ("cold", nothing with { Standing = Standing.Cold, Figure = false }), ("cannot tell", nothing with { Standing = Standing.CannotTell }),
            ("rumour", full with { OnMap = true, RumourPrice = 99_990 }),
            ("refund", nothing with { Wrong = true, Refunded = 150_000, Standing = Standing.Cold, Figure = false, Button = Refusal.NotForSale }),
            ("no figures", full with { Looks = null, Next = Part.Likeness, Figures = false, Button = Refusal.None }),
        };
        pages.AddRange(Enum.GetValues<Refusal>().Where(r => r != Refusal.None).Select(r => ($"grey {r}", nothing with { Button = r })));
        pages.AddRange(Enum.GetValues<Refusal>().Where(r => r != Refusal.None).Select(r => ($"update {r}", full with { Update = r })));

        pages.AddRange(Enum.GetValues<Refusal>().Where(r => r != Refusal.None).Select(r => ($"rumour {r}", full with { OnMap = true, RumourPrice = 99_990, Rumour = r })));

        var art = PosterLayout.Art.ToHashSet(StringComparer.Ordinal);
        IReadOnlyList<UiControl> Arrange(PageFacts? facts, int w, int h, float scale, string message = "", IReadOnlySet<string>? have = null, string? wheel = null, bool readingPoster = false)
        {
            var host = new MyGuiScreenHost(resources);
            host.Register(PosterWindow.Screen, layout);
            host.Open(PosterWindow.Screen);
            UiBindings Bound(string _)
            {
                float ui = h / 1080f * scale;
                // A rough height (the game measures it with its own fonts): enough to see whether a box gets its bar and scrolls.
                var b = new UiBindings
                {
                    TemplateScale = ui,
                    TextHeight = c => MyGuiTextTags.Strip(c.Caption).Split('\n').Sum(l => MathF.Max(1, MathF.Ceiling(l.Length * 7.2f * ui / MathF.Max(1, c.Bounds.Width)))) * 17 * ui,
                };
                foreach (string button in (string[])[PosterLayout.Buy, PosterLayout.Update, PosterLayout.Rumour]) b.Disabled.Add(button);   // as the game binds every window's
                var (width, height) = PosterLayout.Size(w, h, ui);
                if (facts is null)
                {
                    b.Positions[PosterLayout.Root] = new UiRect(0, 0, width, height);
                    b.Hidden.Add(PosterLayout.Root);
                }
                else
                {
                    var page = Words.Make(facts);
                    PosterWindow.Fill(b, page, width, height, have ?? art, page.Stage == FigureStage.None ? null : "figure", message, 250, new BuyOffer(5, Part.Strength, 777).Action, new RumourOffer(5, 12.5, 50).Action, readingPoster);
                }

                return b;
            }

            var controls = host.Arrange(w, h, Bound).Single(f => f.Id == PosterWindow.Screen).Controls;
            if (wheel is null) return controls;

            var over = controls.First(c => c.Name == wheel).Bounds;
            host.Wheel(new Vector2(over.X + over.Width / 2, over.Y + over.Height / 2), -2);
            return host.Arrange(w, h, Bound).Single(f => f.Id == PosterWindow.Screen).Controls;
        }

        var all = new List<Out>();
        int outside = 0, shape = 0, over = 0, checkedPairs = 0;
        foreach (var (w, h) in new[] { (1280, 720), (1920, 1080), (3840, 2160), (2560, 1080) })
            foreach (float scale in (float[])[0.5f, 1, 2])
            {
                float ui = h / 1080f * scale;
                var (width, height) = PosterLayout.Size(w, h, ui);
                bool fullSize = width >= PosterLayout.Width * ui - 1.5f;
                string at = $"{w}x{h} at {scale * 100:0}%";
                foreach (var (what, facts) in pages)
                    foreach (string message in what == "nothing known" ? (string[])["", Words.Refused(Refusal.NoBuyer)] : [""])
                    {
                        var controls = Arrange(facts, w, h, scale, message);
                        var mine = controls.Where(c => c.Name.StartsWith("Bd", StringComparison.Ordinal)).ToList();
                        var root = mine.First(c => c.Name == PosterLayout.Root).Bounds;
                        if (root.X < 0 || root.Y < 0 || root.X + root.Width > w || root.Y + root.Height > h || fullSize && MathF.Abs(root.Width / root.Height / (PosterLayout.Width / PosterLayout.Height) - 1) > 0.02f)
                        { shape++; Console.WriteLine($"  {at}, {what}: the window is {root}"); }
                        foreach (var c in mine.Where(c => c.Bounds.X < root.X - 0.5f || c.Bounds.Y < root.Y - 0.5f || c.Bounds.X + c.Bounds.Width > root.X + root.Width + 0.5f
                            || c.Bounds.Y + c.Bounds.Height > root.Y + root.Height + 0.5f)) { outside++; if (outside < 6) Console.WriteLine($"  {at}, {what}: {c.Name} {c.Bounds} is outside {root}"); }
                        var picture = mine.First(c => c.Name == PosterLayout.Picture).Bounds;
                        if (MathF.Abs(picture.Width / picture.Height * 1.5f - 1) > 0.02f) { shape++; if (shape < 6) Console.WriteLine($"  {at}: the picture is {picture}"); }
                        foreach (string line in Overlaps(mine, ref checkedPairs)) { over++; if (over < 10) Console.WriteLine($"  {at}, {what}: {line}"); }
                        all.Add(new Out(what + (message.Length > 0 ? " + message" : ""), at, fullSize, ui, [.. mine.Select(c => Export(resources, layout, c, ui))]));
                    }
            }

        Say.Check(outside == 0 && shape == 0, $"4.1 {all.Count} arrangements: the window is on the screen and keeps its shape, as does the picture ({shape} not); {outside} controls outside it");
        Say.Check(over == 0 && checkedPairs > 1000, $"4.2 {checkedPairs} pairs of controls: {over} overlap by accident");

        // Control: one control moved onto another is seen.
        var moved = Arrange(nothing, 1920, 1080, 1).Where(c => c.Name.StartsWith("Bd", StringComparison.Ordinal)).ToList();
        int one = moved.FindIndex(c => c.Name == "BdNext"), ignored = 0;
        moved[one] = moved[one] with { Bounds = moved.First(c => c.Name == PosterLayout.Buy).Bounds };
        Say.Check(Overlaps(moved, ref ignored).Any(l => l.Contains("BdNext")), "4.2 control: a control moved onto the button is seen");

        static string Places(IEnumerable<UiControl> controls) => string.Join("\n", controls.Select(c => $"{c.Name} {c.Type} {c.Bounds} {c.Caption} {c.Action} {c.Enabled} {string.Join(",", c.Properties.OrderBy(p => p.Key).Select(p => p.Key + "=" + p.Value))}"));
        var other = nothing with { Text = "Short." };
        Say.Check(Places(Arrange(nothing, 1920, 1080, 1)) == Places(Arrange(other with { Standing = Standing.Home }, 1920, 1080, 1))
            && Places(Arrange(nothing, 1920, 1080, 1)) != Places(Arrange(other with { Place = full.Place }, 1920, 1080, 1)),
            "4.3 with nothing known, two targets that differ in everything unknown give the same controls (and a known place does not)");

        // As the game wraps and then colours a text (UiPainter.LayOutText and DrawRuns): every line it draws must be found in the text.
        static bool Found(string text)
        {
            string plain = MyGuiTextTags.Parse(text).Plain;
            int cursor = 0;
            foreach (string line in plain.Split('\n').Select(l => System.Text.RegularExpressions.Regex.Replace(l, " +", " ")))
            {
                int at = plain.IndexOf(line, cursor, StringComparison.Ordinal);
                if (at < 0) return false;
                cursor = at + line.Length;
            }

            return true;
        }

        var spaced = full with { Place = full.Place! with { Names = ["Two  Spaces", " Ends with one "] }, Looks = full.Looks! with { Race = "Race  Name" } };
        var coloured = Arrange(spaced, 1920, 1080, 1).Select(c => c.Caption).Where(t => MyGuiTextTags.Parse(t).Runs.Count > 1).Distinct().ToList();   // a scroll box's text is in a part inside it
        Say.Check(coloured.Count >= 3 && coloured.Any(t => t.Contains("Two Spaces")) && coloured.Any(t => t.Contains("Race Name")) && coloured.All(Found) && !Found("#AA9E85Armed with:  #E0D6BDBlade"),
            $"4.7 every coloured line is found where its colours were counted, names with extra spaces too ({coloured.Count} boxes; control: two spaces after a label are not)");
        var (gold, dim) = (Arrange(nothing, 1920, 1080, 1).First(c => c.Name == PosterLayout.Buy), Arrange(nothing with { Button = Refusal.NoCats }, 1920, 1080, 1).First(c => c.Name == PosterLayout.Buy));
        Say.Check(MyGuiTextTags.Parse(gold.Caption).Runs.Count == 1 && MyGuiTextTags.Parse(dim.Caption).Runs.Count == 0 && MyGuiTextTags.Strip(gold.Caption) == MyGuiTextTags.Strip(dim.Caption),
            "4.8 BUY has its own bright colour only when it can be clicked");

        UiControl Button(PageFacts f, string which) => Arrange(f, 1920, 1080, 1).First(c => c.Name == which);
        var (on, off, update) = (Button(nothing, PosterLayout.Buy), Button(nothing with { Button = Refusal.NoCats }, PosterLayout.Buy), Button(full, PosterLayout.Update));
        Say.Check(on.Enabled && BuyOffer.Read(on.Action) == new BuyOffer(5, Part.Strength, 777) && !off.Enabled && BuyOffer.Read(off.Action) is null && update is { Enabled: true, Action: "update" }
            && Arrange(nothing, 1920, 1080, 1).All(c => c.Name != PosterLayout.Update), $"4.4 buttons: on '{on.Action}', off '{off.Action}' ({off.Enabled}), update '{update.Action}', and no Update before part 3");
        var (hear, quiet) = (Button(full with { RumourPrice = 50 }, PosterLayout.Rumour), Button(full with { RumourPrice = 50, Rumour = Refusal.NoNews }, PosterLayout.Rumour));
        Say.Check(hear.Enabled && RumourOffer.Read(hear.Action) == new RumourOffer(5, 12.5, 50) && !quiet.Enabled && RumourOffer.Read(quiet.Action) is null
            && Arrange(nothing, 1920, 1080, 1).All(c => c.Name != PosterLayout.Rumour), $"4.9 UPDATE RUMOUR: on '{hear.Action}', off '{quiet.Action}', and none before part 1");
        foreach (var stamp in Enum.GetValues<StateStamp>())
        {
            var facts = full with { Standing = stamp switch { StateStamp.None => Standing.Seen, StateStamp.NoBounty => Standing.NoBounty, StateStamp.ColdTrail => Standing.Cold, _ => Standing.Closed },
                Why = stamp switch { StateStamp.Dead => ClosedWhy.Dead, StateStamp.Captured => ClosedWhy.Caged, StateStamp.Recruited => ClosedWhy.Yours, _ => ClosedWhy.None } };
            var shown = Arrange(facts, 1920, 1080, 1).FirstOrDefault(c => c.Name == "BdState");
            Say.Check(stamp == StateStamp.None ? shown is null : shown?.Properties["ImageTexture"] == PosterLayout.StateFile(stamp), $"4.10 the stamp {stamp}: {shown?.Properties.GetValueOrDefault("ImageTexture") ?? "none"}");
        }

        Say.Check(Arrange(null, 1920, 1080, 1).All(c => !c.Name.StartsWith("Bd", StringComparison.Ordinal)), "4.4 another world's window shows nothing");
        var without = Arrange(full, 1920, 1080, 1, have: new HashSet<string> { PosterLayout.White });
        Say.Check(without.All(c => !c.Properties.TryGetValue("ImageTexture", out string? t) || t is PosterLayout.White or "figure") && without.Any(c => c.Name == "BdBar1")
            && without.All(c => c.Name is not ("BdBackdrop" or "BdStamp")), "4.5 control: a missing picture is hidden, and never asked for");

        // Every box that scrolls really does: a bar when its text is too long (none when it is short), and the wheel moves the text.
        string[] boxes = ["BdPlaceText", "BdFightText", "BdLooksText", "BdText"];
        static float Scrolled(IEnumerable<UiControl> controls, string box) =>
            controls.Where(c => c.Name.StartsWith(box + "@", StringComparison.Ordinal) && c.Properties.ContainsKey("TextScroll"))
                .Select(c => float.Parse(c.Properties["TextScroll"], System.Globalization.CultureInfo.InvariantCulture)).DefaultIfEmpty(-1).First();
        static bool Bar(IEnumerable<UiControl> controls, string box) => controls.Any(c => c.Name.StartsWith(box + "@VScroll", StringComparison.Ordinal) || c.Name.StartsWith(box + "@", StringComparison.Ordinal) && c.Type == "ScrollBar");
        string longText = string.Concat(Enumerable.Repeat("A very long line of words that has to wrap. ", 180));
        var longest = full with
        {
            Text = longText, Place = full.Place! with { Names = [longText] }, Fight = full.Fight! with { Weapons = [longText] }, Looks = full.Looks! with { Worn = [longText] },
        };
        var brief = full with
        {
            Text = "Short.", Place = full.Place! with { Names = ["Vain"] }, Fight = full.Fight! with { Weapons = ["Katana"] }, Looks = full.Looks! with { Race = "Shek", Worn = ["Hat"] },
        };
        foreach (string box in boxes)
        {
            bool poster = box == PosterLayout.PosterText;
            var (still, rolled, little) = (Arrange(longest, 1920, 1080, 1, readingPoster: poster),
                Arrange(longest, 1920, 1080, 1, wheel: box, readingPoster: poster), Arrange(brief, 1920, 1080, 1, readingPoster: poster));
            Say.Check(Bar(still, box) && Scrolled(still, box) == 0 && Scrolled(rolled, box) > 20 && !Bar(little, box) && Scrolled(little, box) < 0,
                $"4.5 {box}: long text has a bar ({Bar(still, box)}) and the wheel moves it ({Scrolled(still, box)} -> {Scrolled(rolled, box)}); short text has no bar ({Bar(little, box)})");
        }

        foreach (var (w, h) in new[] { (1280, 720), (1920, 1080), (3840, 2160), (2560, 1080) })
        foreach (float scale in (float[])[0.5f, 1, 2])
        {
            var dossier = Arrange(full, w, h, scale);
            var poster = Arrange(full, w, h, scale, readingPoster: true);
            var locked = Arrange(nothing, w, h, scale, readingPoster: true);
            var cold = Arrange(new PageFacts { Name = "Unknown", Target = false, Text = "A new synthetic notice." }, w, h, scale, readingPoster: true);
            var pane = poster.First(c => c.Name == PosterLayout.PosterText).Bounds;
            var frame = poster.First(c => c.Name == PosterLayout.Root).Bounds;
            Say.Check(pane.Width > frame.Width * 0.9f && pane.Height > frame.Height * 0.75f
                && dossier.All(c => !c.Name.StartsWith(PosterLayout.PosterText, StringComparison.Ordinal))
                && poster.All(c => c.Name != PosterLayout.Picture && c.Name != PosterLayout.Buy)
                && poster.Any(c => c.Name == PosterLayout.DossierTab && c.Action == "dossier")
                && dossier.Any(c => c.Name == PosterLayout.PosterTab && c.Action == "poster")
                && locked.Any(c => c.Caption.Contains("Learn the target’s location"))
                && locked.All(c => !c.Caption.Contains(text))
                && cold.Any(c => c.Caption.Contains("A new synthetic notice.")), $"4.11 dedicated poster pane at {w}x{h} {scale:P0}: tabs, full text area, lock, and cold case");
        }

        int fits = 0;
        foreach (var (w, h) in new[] { (1280, 720), (1920, 1080), (3840, 2160), (2560, 1080) })
        {
            if (!Bar(Arrange(full, w, h, 1, readingPoster: true), PosterLayout.PosterText)) fits++;
        }
        Say.Check(fits == 4, $"4.12 longest catalog description ({text.Length} characters) fits without scrolling at {fits}/4 resolutions at 100% scale");

        foreach (var (label, facts) in new[] { ("Poster tab", full), ("Poster tab locked", nothing) })
        {
            var controls = Arrange(facts, 1920, 1080, 1, readingPoster: true);
            all.Add(new Out(label, "1920x1080 at 100%", true, 1, [.. controls.Where(c => c.Name.StartsWith("Bd", StringComparison.Ordinal))
                .Select(c => Export(resources, layout, c, 1))]));
        }

        // Control for the text: a button whose words are too long. The Python half must fail it.
        var longer = Arrange(nothing, 1920, 1080, 1).Where(c => c.Name.StartsWith("Bd", StringComparison.Ordinal))
            .Select(c => c.Name == PosterLayout.Buy ? c with { Caption = "BUY MORE INFORMATION ABOUT THIS WANTED PERSON c.150,000" } : c);
        var dark = Arrange(full, 1920, 1080, 1, readingPoster: true).Where(c => c.Name.StartsWith("BdText", StringComparison.Ordinal)).Select(c => c with { Caption = MyGuiTextTags.Strip(c.Caption) });
        all.Add(new Out("CONTROL dark", "1920x1080 at 100%", true, 1, [.. dark.Select(c => Export(resources, layout, c, 1))]));
        all.Add(new Out("CONTROL too long", "1920x1080 at 100%", true, 1, [.. longer.Select(c => Export(resources, layout, c, 1))]));
        File.WriteAllText(json, JsonSerializer.Serialize(new { fonts = Path.Combine(gui, "fonts"), art = AppContext.BaseDirectory, arrangements = all }));
        Say.Check(new FileInfo(json).Length > 100_000, $"4.5 {all.Count} arrangements written for the text check");
    }

    /// <summary>The colour the game starts a control's text with.</summary>
    static string Ink(MyGuiResources resources, UiControl c)
    {
        var runs = MyGuiTextTags.Parse(c.Caption).Runs;
        var ink = runs.Count > 0 && runs[0].Start == 0 ? new Vector4(runs[0].Colour, 1) : MyGuiColours.Text(resources, c, c.Enabled ? "normal" : "disabled", c.Enabled ? new Vector4(0.92f, 0.92f, 0.88f, 1) : new Vector4(0.45f, 0.43f, 0.38f, 1));
        return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{ink.X:0.###} {ink.Y:0.###} {ink.Z:0.###}");
    }

    static OutControl Export(MyGuiResources resources, MyGuiLayout layout, UiControl c, float scale)
    {
        var t = UiTextLayout.ContentRect(resources, c, scale);
        string font = c.Properties.GetValueOrDefault("FontName") ?? "Kenshi_StandardFont_Medium";
        return new OutControl(c.Name, c.Type, c.Bounds.X, c.Bounds.Y, c.Bounds.Width, c.Bounds.Height, t.X, t.Y, t.Width, t.Height, c.Caption, font,
            c.Properties.GetValueOrDefault("TextAlign") ?? "Left VCenter", c.Properties.GetValueOrDefault("WordWrap") == "true", layout.Find(c.Name.Split('@')[0])?.Properties.GetValueOrDefault("VisibleVScroll") == "true" && c.Name.Contains('@'),
            c.Properties.GetValueOrDefault("ImageTexture") ?? "", c.Properties.GetValueOrDefault("Colour") ?? "", Ink(resources, c), c.Enabled);
    }

    /// <summary>Pairs that stand on each other by accident.</summary>
    static List<string> Overlaps(IReadOnlyList<UiControl> controls, ref int pairs)
    {
        string[] onPicture = [PosterLayout.Picture, "BdBackdrop", PosterLayout.Figure];   // the words and stamps stand on these, never on each other
        var found = new List<string>();
        var seen = controls.Where(c => c.Name != PosterLayout.Root && !c.Name.Contains('@') && c.Bounds is { Width: > 0, Height: > 0 }).DistinctBy(c => c.Name).ToList();
        for (int i = 0; i < seen.Count; i++)
            for (int j = i + 1; j < seen.Count; j++)
            {
                var (a, b) = (seen[i], seen[j]);
                string[] onTop = ["BdNoFigure", "BdStamp", "BdState"];
                if (onPicture.Contains(a.Name) && (onPicture.Contains(b.Name) || onTop.Contains(b.Name)) || onPicture.Contains(b.Name) && onTop.Contains(a.Name)) continue;
                if ((a.Name, b.Name) is (PosterLayout.Glow, PosterLayout.Update) or (PosterLayout.Update, PosterLayout.Glow)) continue;
                if (Inside(a, b) || Inside(b, a)) continue;

                pairs++;
                float w = MathF.Min(a.Bounds.X + a.Bounds.Width, b.Bounds.X + b.Bounds.Width) - MathF.Max(a.Bounds.X, b.Bounds.X);
                float h = MathF.Min(a.Bounds.Y + a.Bounds.Height, b.Bounds.Y + b.Bounds.Height) - MathF.Max(a.Bounds.Y, b.Bounds.Y);
                if (w > 1.01f && h > 1.01f) found.Add($"{a.Name} {a.Bounds} and {b.Name} {b.Bounds}");
            }

        return found;

        // A part's box and what is really inside it.
        static bool Inside(UiControl box, UiControl c) => (box.Name == PosterLayout.Details || PosterLayout.Boxes.Any(b => b.Name == box.Name)) && c.Bounds.X >= box.Bounds.X - 1 && c.Bounds.Y >= box.Bounds.Y - 1
            && c.Bounds.X + c.Bounds.Width <= box.Bounds.X + box.Bounds.Width + 1 && c.Bounds.Y + c.Bounds.Height <= box.Bounds.Y + box.Bounds.Height + 1;
    }
}
