using System.Collections;
using System.Reflection;
using Meitou.Data.Ui;

namespace BountyDossiersTest;

/// <summary>What the real Quest Log holds and draws about someone's bounty, read by name (nothing here references it). Window thread.</summary>
internal static class QuestLogView
{
    const BindingFlags Any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    static Type Of(string name) => (AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "QuestLog")
        ?? throw new InvalidOperationException("no Quest Log")).GetType("QuestLog." + name, throwOnError: true)!;

    static object? Get(object? of, string name) => of?.GetType().GetProperty(name, Any)!.GetValue(of);

    /// <summary>Selects and tracks the bounty, as a click on its row and TRACK do.</summary>
    internal static string Pick(string record)
    {
        string id = "Bounties:" + record;
        object state = Of("Ui.UiState").GetField("Current", Any)!.GetValue(null)!;
        state.GetType().GetProperty("Group")!.SetValue(state, "Bounties");
        state.GetType().GetProperty("Entry")!.SetValue(state, id);
        Of("Live.Inbox").GetMethod("Track")!.Invoke(null, [id, true]);
        return "picked";
    }

    internal static string State(string record, IReadOnlyList<UiControl> drawn)
    {
        string id = "Bounties:" + record;
        object snap = Of("Live.Tracker").GetField("Published", Any)!.GetValue(null)!;
        object? catalog = Of("Data.CatalogStore").GetProperty("Current", Any)!.GetValue(null);
        if (catalog is null || !((IDictionary)Get(catalog, "ById")!).Contains(id)) return "{\"entry\":false}";

        object entry = ((IDictionary)Get(catalog, "ById")!)[id]!;
        object? place = snap.GetType().GetMethod("PositionOf", [Of("Data.QuestEntry")])!.Invoke(snap, [entry]);
        return System.Text.Json.JsonSerializer.Serialize(new
        {
            entry = true, tick = Get(snap, "Tick"), link = Of("Live.PlaceLink").GetField("State", Any)!.GetValue(null),
            hidden = ((IEnumerable<string>)Get(snap, "HiddenPlaces")!).Contains(record), hiddenPeople = ((IEnumerable<string>)Get(snap, "HiddenPlaces")!).Count(),
            tracked = ((IEnumerable<string>)Get(snap, "Tracked")!).Contains(id), place = place is System.Numerics.Vector3 p ? new[] { p.X, p.Z } : null,
            known = BountyDossiers.Api.LocationKnown(record),
            pin = drawn.Any(c => c.Name == "questlog-pin-" + id), pins = drawn.Count(c => c.Name.StartsWith("questlog-pin-", StringComparison.Ordinal) && !c.Name.EndsWith("-label", StringComparison.Ordinal) && !c.Name.EndsWith("-shadow", StringComparison.Ordinal)),
        });
    }
}
