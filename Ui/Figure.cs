using System.Numerics;
using System.Reflection;
using BountyDossiers.Core;
using BountyDossiers.Game;
using HarmonyLib;
using Meitou.Data.Characters;
using Meitou.Game.Rendering.Characters;
using Meitou.Game.Rendering.Frame;
using Meitou.Game.Rendering.Gpu;
using Meitou.Game.Rendering.Ui;
using Meitou.Modding;
using Meitou.Simulation;

namespace BountyDossiers.Ui;

/// <summary>
/// Draws one person of ours on the game's character stage, in OUR OWN targets, after everyone else (spec section 9; M0's proven drawing). The stage's
/// fields are swapped for ours only during our draw, and always put back, even after an error. Everything is on the window (render) thread. A missing
/// member, a hook that is not in, a Mac, or repeated errors turn off only the figure.
/// </summary>
internal static class Figure
{
    /// <summary>Our own draw key: the game's are positive, NUE's count up from the smallest number, ours sits between.</summary>
    internal const long DrawKey = -0x4244_0000_0000_0001;

    /// <summary>
    /// Every picture has its own name, never used again. The game may use a window's last layout for a little longer, and that one may only ever
    /// find the picture it was made for: the next person's, without the black on it, would give them away.
    /// </summary>
    const string NamePrefix = "BountyDossiers:figure:";

    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    static readonly Type? Renderer = AccessTools.TypeByName("Meitou.Game.Rendering.Characters.CharacterRenderer");
    static readonly Type? Host = AccessTools.TypeByName("Meitou.Game.GameHost");
    /// <summary>The game's character draw list and portrait keys (Meitou 0.26.3 nightly 20261206 moved them off GameHost into this class).</summary>
    static readonly Type? Feed = AccessTools.TypeByName("Meitou.Game.Host.WorldSync.CharacterFeed");
    static readonly Type? Resolve = AccessTools.TypeByName("Meitou.Game.Rendering.Characters.PreviewResolve");

    /// <summary>What is swapped: the stage's seven fields, and the studio's shading texture with its number (both follow the picture's size).</summary>
    static readonly string[] SwapNames =
        ["_stageColour", "_stageDepth", "_stageSampled", "_stageHdr", "_stageHdrDepth", "_stageHdrSampled", "_stageHdrScale", "_studioAo", "_studioAoIndex"];

    /// <summary>Their types: a member that became something else counts as missing.</summary>
    static readonly Type[] SwapTypes = [typeof(GpuTexture), typeof(GpuTexture), typeof(SampledTexture), typeof(GpuTexture), typeof(GpuTexture), typeof(SampledTexture), typeof(int),
        typeof(GpuTexture), typeof(uint)];

    /// <summary>The only method of that name (and those parameters), or null: two matches must not stop the whole mod.</summary>
    internal static MethodInfo? One(Type? type, string name, Type[]? parameters = null)
    {
        var found = type?.GetMethods(Any | BindingFlags.Static).Where(m => m.Name == name
            && (parameters is null || m.GetParameters().Select(p => p.ParameterType).SequenceEqual(parameters))).ToList();
        return found is [var only] ? only : null;
    }

    static readonly FieldInfo?[] Swap = [.. SwapNames.Select(n => Renderer?.GetField(n, Any))];
    static readonly PropertyInfo? Request = Renderer?.GetProperty("StageRequest", Any), View = Renderer?.GetProperty("StageView", Any),
        Studio = Renderer?.GetProperty("StageStudio", Any), GpuOf = Renderer?.GetProperty("Gpu", Any), LookOf = Renderer?.GetProperty("Look", Any),
        Casters = Renderer?.GetProperty("StageCasters", Any);
    static readonly MethodInfo? Draw = One(Renderer, "DrawStage", []), ResolveStage = One(Renderer, "ResolveStage", []),
        Scale = One(Renderer, "StageScale"), LiveIndex = One(Renderer, "LiveIndex"),
        Targets = One(Resolve, "Targets");
    static readonly FieldInfo? PlayerOf = Host?.GetField("Player", Any);

    /// <summary>The interface's pictures. Not its UiPainter: that is made only when the original's style is drawn, so in the Meitou style there is none.</summary>
    static readonly PropertyInfo? PainterOf = PlayerOf?.FieldType.GetProperty("UiTextures", Any);
    /// <summary>The feed's game host (its primary constructor's field): the hooked list's owner is the feed, the interface hangs off the host.</summary>
    static readonly FieldInfo? FeedHost = Host is null ? null : Feed?.GetFields(Any).FirstOrDefault(f => f.FieldType == Host);

    /// <summary>The members that are missing, or null.</summary>
    internal static string? Missing()
    {
        var gone = SwapNames.Where((_, i) => Swap[i] is not { } f || (Nullable.GetUnderlyingType(f.FieldType) ?? f.FieldType) != SwapTypes[i]).ToList();
        foreach (var (name, member) in new (string, MemberInfo?)[]
        {
            ("StageRequest", Request), ("StageView", View), ("StageStudio", Studio), ("Gpu", GpuOf), ("Look", LookOf), ("StageCasters", Casters), ("DrawStage", Draw), ("ResolveStage", ResolveStage),
            ("StageScale", Scale), ("LiveIndex", LiveIndex), ("PreviewResolve.Targets", Targets), ("GameHost.Player", PlayerOf), ("PlayerInterface.UiTextures", PainterOf), ("CharacterFeed's GameHost", FeedHost),
        })
            if (member is null) gone.Add(name);
        if (Request?.SetMethod is null || View?.SetMethod is null || Studio?.SetMethod is null || Casters?.SetMethod is null)
            gone.Add("a StageRequest/StageView/StageStudio/StageCasters setter");
        if (PainterOf is not null && PainterOf.PropertyType != typeof(UiTextureStore)) gone.Add("UiTextures' type");
        return gone.Count == 0 ? null : string.Join(", ", gone);
    }

    internal static MethodBase? FillTarget() => One(Feed, "FillDrawList");

    /// <summary>The game host of a hooked feed (the <see cref="FillTarget"/> instance).</summary>
    internal static object? HostOf(object feed) => FeedHost?.GetValue(feed);
    internal static MethodBase? KeysTarget() => One(Renderer, "GatherPortraitKeys", []);
    internal static MethodBase? DrawTarget() => One(Renderer, "DrawPortraits", []);
    internal static MethodBase? DisposeTarget() => One(Renderer, "Dispose", []);

    #region What is drawn

    /// <summary>
    /// One picture: which opening (so which world), which person, at which stage and size. A drawn picture is used only for exactly the one that is
    /// wanted, so a full figure can never be shown where a black or a blurred one belongs.
    /// </summary>
    internal sealed record Wanted(long Opening, Subject Subject, FigureStage Stage, int Width, int Height);

    static bool s_on;
    static int s_failed;
    static Wanted? s_wanted;
    static (Wanted Of, UiTextureStore Painter, string Name)? s_drawn;
    static long s_asked, s_names;

    /// <summary>What the target holds: the picture it was made for, and its name.</summary>
    static (Wanted Of, string Name)? s_target;

    /// <summary>Replaced pictures a layout may still name, and when they were replaced.</summary>
    static readonly List<(GpuTexture Texture, long At)> s_old = [];
    static Vector3? s_anchor;
    /// <summary>Whether the character editor is open, asked while drawing (<see cref="FigureRule.Draws"/>).</summary>
    internal static Func<bool> Editor = () => false;
    static long s_failedAt;
    static float s_yaw = FigureRule.StartYaw;
    static object? s_host;

    /// <summary>For the test-only mod.</summary>
    internal static long Draws, NotReady, Failures, TexturesMade, TexturesFreed, StudioMade;
    internal static string LastError = "";
    internal static int FailLeft;
    internal static GpuTexture? Picture => s_ours[0] as GpuTexture;
    internal static Wanted? Drawn => s_drawn?.Of;
    /// <summary>The swapped fields as they are now (the game's or NUE's), for the test-only mod.</summary>
    internal static object?[] Theirs(object renderer) => [.. Swap.Select(f => f!.GetValue(renderer)), Request!.GetValue(renderer)];

    /// <summary>The figure works on this computer. Without it part 3 is not for sale (Metal, on Macs, never draws the portraits).</summary>
    internal static bool Supported => s_on && s_failed < FigureRule.MostFailures;

    /// <summary>The full picture is on the screen.</summary>
    internal static bool Showing => s_wanted is { } w && s_drawn is { } d && d.Of == w;

    /// <summary>All of the figure's hooks are in, and everything it needs is there.</summary>
    internal static void TurnOn(bool hooks) => s_on = hooks && Missing() is null && !OperatingSystem.IsMacOS();

    /// <summary>Another opening: it faces forwards again, and nothing drawn before may be shown.</summary>
    internal static void Reset() => (s_wanted, s_drawn, s_yaw) = (null, null, FigureRule.StartYaw);

    internal static void Turn(float pixels)
    {
        if (float.IsFinite(pixels)) s_yaw = MathF.IEEERemainder(s_yaw + pixels * 0.01f, MathF.Tau);
    }

    /// <summary>
    /// Called when the window is laid out: what it shows. Gives the picture's name, or null while that very picture has not been drawn, or the game's
    /// painter does not have it (asking for one it does not have stops its drawing).
    /// </summary>
    internal static string? Ask(PosterView view, FigureStage stage, float width)
    {
        s_asked = Environment.TickCount64;
        if (!Supported || stage == FigureStage.None || view.Subject is not { } subject)
        {
            s_wanted = null;
            return null;
        }

        var (w, h) = FigureRule.Size(stage, width);
        var wanted = new Wanted(view.Opening, subject, stage, w, h);
        if (wanted != s_wanted) s_wanted = wanted;
        return s_drawn is { } d && d.Of == wanted && ReferenceEquals(d.Painter, Painter()) && d.Painter.HasTexture(d.Name) ? d.Name : null;
    }

    /// <summary>Once a frame: where our hidden person stands, and whether anything is drawn. A window that is not laid out any more asks for nothing.</summary>
    internal static void Frame(ModFrame frame, bool windowOpen)
    {
        s_anchor = null;
        foreach (var c in frame.Snapshot.Characters)
        {
            if (!c.IsPlayer) continue;
            s_anchor = c.Position;
            break;
        }

        long now = Environment.TickCount64;
        if (!windowOpen || FigureRule.IsGone(s_asked, now)) (s_wanted, s_drawn) = (null, null);
        for (int i = s_old.Count - 1; i >= 0; i--)
        {
            if (!FigureRule.CanFree(s_old[i].At, now)) continue;
            s_old[i].Texture.Dispose();
            s_old.RemoveAt(i);
            TexturesFreed++;
        }
    }

    /// <summary>
    /// The game keeps how far each box of a window was scrolled, so the next poster would open scrolled down. It has no call for this: without the
    /// members, that is all that happens.
    /// </summary>
    internal static void ResetScroll(string screen)
    {
        try
        {
            if (s_host is { } host && PlayerOf?.GetValue(host) is { } player && player.GetType().GetField("FaithfulScreens", Any)?.GetValue(player) is { } screens
                && screens.GetType().GetField("_screens", Any)?.GetValue(screens) is System.Collections.IDictionary all && all.Contains(screen)
                && all[screen] is { } kept && kept.GetType().GetProperty("Scroll", Any)?.GetValue(kept) is System.Collections.IDictionary scroll) scroll.Clear();
        }
        catch (Exception) { }
    }

    static UiTextureStore? Painter() => s_host is { } host && PlayerOf!.GetValue(host) is { } player ? PainterOf!.GetValue(player) as UiTextureStore : null;

    /// <summary>What to draw this frame. The window must still show the same opening in the running world, or nothing is drawn (the title, a load).</summary>
    static Wanted? Now()
    {
        long now = Environment.TickCount64;
        return s_wanted is { } w && FigureRule.Draws(Supported, FigureRule.CanTry(s_failed, s_failedAt, now), Editor(), true, s_asked, now)
            && PosterWindow.Shown is { } v && v.Opening == w.Opening && ReferenceEquals(v.Subject, w.Subject) ? w : null;
    }

    #endregion

    #region Hooks

    /// <summary>After the game (and NUE) filled the list: our person, hidden in the world, only posed for the stage.</summary>
    public static void AfterFill(object __instance, CharacterDrawList list)
    {
        try
        {
            s_host = HostOf(__instance);
            PosterWindow.CloseAtTitle();
            if (Now() is not { } w || s_anchor is not { } at) return;

            var look = w.Subject.Look;
            list.Items.Add(new CharacterInstance(DrawKey, look, at, 0, [new CharacterPose(look.Body?.IdleStance ?? "idle_stand_relax", 0, 1)])
            {
                Hidden = true, FullRateAnimation = true, Scale = w.Subject.Scale,
                Build = w.Subject.Body is { } b ? new BodyBuild(b.Muscle, b.Definition, b.Starvation, b.ShapeMuscle, b.ShapeStarvation) : null,
            });
        }
        catch (Exception e) { Fail("fill", e); }
    }

    /// <summary>Our key is posed however far away. The stage request itself is set only while we draw (NUE skips its own figure when one is set).</summary>
    public static void AfterKeys(HashSet<long> ____portraitKeys)
    {
        if (Now() is not null) ____portraitKeys.Add(DrawKey);
    }

    /// <summary>Last of all: everyone else's stage is drawn and handed over.</summary>
    public static void AfterDraw(object __instance)
    {
        try
        {
            if (Now() is not { } w || Painter() is not { } painter || Request!.GetValue(__instance) is not null) return;
            if (!ReferenceEquals(s_owner, __instance)) { Free(s_owner); s_owner = __instance; }

            // Not posed yet (its model is still loading): nothing is drawn, and the window shows the empty backdrop.
            if ((int)LiveIndex!.Invoke(__instance, [DrawKey])! < 0)
            {
                (NotReady, s_drawn) = (NotReady + 1, null);
                return;
            }

            // Until this draw is finished, what is in our target belongs to nobody.
            s_drawn = null;
            string name = Prepare(__instance, w);
            object? before = s_ours[7];
            DrawOurs(__instance, w);
            if (!ReferenceEquals(before, s_ours[7]))
            {
                StudioMade++;
                TexturesMade++;
                if (before is not null) TexturesFreed++;   // the game freed the one it replaced
            }

            painter.SetTexture(name, (GpuTexture)s_ours[0]!, ((SampledTexture?)s_ours[2])!.Value);
            Draws++;
            (s_drawn, s_failed) = ((w, painter, name), 0);
        }
        catch (Exception e) { Fail("draw", e); }
    }

    /// <summary>The renderer goes (the title, another backend): its device frees nothing of ours, so we do, first.</summary>
    public static void BeforeDispose(object __instance)
    {
        if (ReferenceEquals(s_owner, __instance)) Free(__instance);
    }

    static void Fail(string where, Exception e)
    {
        var real = e.GetBaseException();
        s_drawn = null;
        Failures++;
        s_failed++;
        s_failedAt = Environment.TickCount64;
        LastError = $"{where}: {real.GetType().Name}: {real.Message}";   // the message only for the test-only mod
        if (s_failed is 1 or FigureRule.MostFailures)
            BountyDossiersMod.Context?.LogError($"the figure could not be drawn ({where}: {Trouble.Of(e)}){(Supported ? "" : "; it is off for the rest of the session")}");
    }

    #endregion

    #region Drawing

    /// <summary>Our values of the swapped fields, for <see cref="s_owner"/>.</summary>
    static object?[] s_ours = Blank();
    static object? s_owner;

    static object?[] Blank() => [null, null, null, null, null, default(SampledTexture), 0, null, 0u];

    static void DrawOurs(object renderer, Wanted w)
    {
        object? request = Request!.GetValue(renderer), view = View!.GetValue(renderer), studio = Studio!.GetValue(renderer), casters = Casters!.GetValue(renderer);
        float background = PreviewStudio.Background;
        try
        {
            Swapped(Swap!, renderer, s_ours, () => Stage(renderer, w));
        }
        finally
        {
            Request.SetValue(renderer, request);
            View.SetValue(renderer, view);
            Studio.SetValue(renderer, studio);
            Casters.SetValue(renderer, casters);
            PreviewStudio.Background = background;
        }
    }

    static void Stage(object renderer, Wanted w)
    {
        Casters!.SetValue(renderer, null);   // the character editor leaves its own platform's here
        PreviewStudio.Background = -1;   // a clear (see-through) picture
        Request!.SetValue(renderer, (EditorStageRequest?)new EditorStageRequest(DrawKey, w.Width, w.Height, FigureRule.Yaw(w.Stage, s_yaw), 0.09f,
            54 * Math.Max(1, w.Subject.Scale), false, 0.66f, 0));
        Draw!.Invoke(renderer, null);
        if (FailLeft > 0)
        {
            FailLeft--;
            throw new InvalidOperationException("forced by the test");
        }

        ResolveStage!.Invoke(renderer, null);
    }

    /// <summary>
    /// Runs <paramref name="work"/> with our values in the fields. The work may replace some (a size or look change): what is there afterwards is ours.
    /// Only fields that really got our value are read back, so nothing of the game's can ever be kept (and later freed) as ours.
    /// </summary>
    internal static void Swapped(IReadOnlyList<FieldInfo> fields, object target, object?[] ours, Action work)
    {
        object?[] theirs = [.. fields.Select(f => f.GetValue(target))];
        int set = 0;
        try
        {
            for (; set < fields.Count; set++) fields[set].SetValue(target, ours[set]);
            work();
        }
        finally
        {
            for (int i = 0; i < set; i++)
            {
                ours[i] = fields[i].GetValue(target);
                fields[i].SetValue(target, theirs[i]);
            }
        }
    }

    /// <summary>
    /// Our targets at exactly the size about to be drawn, made BEFORE the swap: the game's own <c>MakeStage</c> would also dispose the resolve and the
    /// portraits' picture, which are shared.
    /// </summary>
    static string Prepare(object renderer, Wanted w)
    {
        var (width, height) = (w.Width, w.Height);
        var gpu = (IGpuContext)GpuOf!.GetValue(renderer)!;
        if (s_ours[0] is null || s_target is not { } held || held.Of != w)
        {
            if (s_ours[0] is GpuTexture replaced) s_old.Add((replaced, Environment.TickCount64));   // a layout may still name it
            s_ours[0] = null;
            Drop(1);
            var made = gpu.CreateTexture(new TextureDesc(InternalFormat.Rgba8, width, height, Use: TextureUse.Sampled | TextureUse.ColourTarget,
                Name: "bounty dossiers stage"));
            s_ours[0] = made;
            s_ours[1] = gpu.CreateTexture(new TextureDesc(InternalFormat.DepthComponent24, width, height, Use: TextureUse.DepthTarget,
                Name: "bounty dossiers stage depth"));
            s_ours[2] = new SampledTexture(gpu.Samplers.Get(SamplerDesc.Clamped(TextureMinFilter.Linear, TextureMagFilter.Linear)), made.View());
            TexturesMade += 2;
            s_target = (w, NamePrefix + ++s_names);
        }

        string name = s_target!.Value.Name;
        var look = (PreviewLook)LookOf!.GetValue(renderer)!;
        if (!look.Enhanced) return name;

        int scale = (int)Scale!.Invoke(renderer, [width, height])!;
        if (s_ours[3] is GpuTexture hdr && hdr.Desc.Width == width * scale && hdr.Desc.Height == height * scale) return name;

        Drop(3);
        Drop(4);
        var targets = ((GpuTexture Colour, GpuTexture Depth, SampledTexture Sampled))Targets!
            .Invoke(null, [gpu, width, height, look with { Supersample = scale }, "bounty dossiers stage hdr"])!;
        (s_ours[3], s_ours[4], s_ours[5], s_ours[6]) = (targets.Colour, targets.Depth, targets.Sampled, scale);
        TexturesMade += 2;
        return name;
    }

    static void Drop(int index)
    {
        if (s_ours[index] is not GpuTexture texture) return;

        texture.Dispose();
        s_ours[index] = null;
        TexturesFreed++;
    }

    static void Free(object? owner)
    {
        s_drawn = null;
        if (owner is null) return;

        try
        {
            if (s_ours[7] is not null && GpuOf!.GetValue(owner) is IGpuContext gpu) gpu.Bindless.Free(BindlessKind.Texture2D, (uint)s_ours[8]!);
            foreach (int i in (int[])[0, 1, 3, 4, 7]) Drop(i);
            foreach (var (texture, _) in s_old) texture.Dispose();
            TexturesFreed += s_old.Count;
        }
        catch (Exception e) { Fail("free", e); }
        finally
        {
            s_ours = Blank();
            s_old.Clear();
            s_target = null;
            s_owner = null;
        }
    }

    #endregion
}
