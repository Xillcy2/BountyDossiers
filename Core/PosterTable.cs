namespace BountyDossiers.Core;

/// <summary>
/// Posters whose person goes by another name, checked by hand against the mod that adds them, the place, race, sex, reward or who pays
/// (<c>bounty-dossier/m1/check_table.py</c>, 2026-11-30). A row is used only when its person exists and is a target, so it needs no mod. Not here because they
/// are not certain: "Four-Teeth" Milton (his poster says a Greenlander in the swamps; the only Milton with a bounty is a Shek in The Hub),
/// High Paladin 'Crusader' and Witch-Hunter (two posters, one place), and Aloysius.
/// </summary>
internal static class PosterTable
{
    /// <summary>Poster (ITEM) id -> CHARACTER id.</summary>
    internal static readonly IReadOnlyDictionary<string, string> Rows = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["56682-Dialogue.mod"] = "7994-D-Dialogue.mod",   // Big Bo -> Bo
        ["56733-Dialogue.mod"] = "56734-Dialogue.mod",   // Old Grey -> Grey
        ["56735-Dialogue.mod"] = "56890-Dialogue.mod",   // Jaegar The Mad -> Jaegar
        ["56786-Dialogue.mod"] = "56889-Dialogue.mod",   // The Red Bandit -> The Red Bandit
        ["65005-Dialogue.mod"] = "65004-Dialogue.mod",   // Simion -> Boss Simion
        ["65254-Dialogue.mod"] = "62981-Dialogue.mod",   // Savant the Skin Eater -> Savant
        ["98165-Dialogue.mod"] = "98164-Dialogue.mod",   // Tora The Gutless -> Tora The Fearless
        ["1533529-Bounties Expanded.mod"] = "1533527-Bounties Expanded.mod",   // The Iron Head -> Felk the Iron Head
        ["1533532-Bounties Expanded.mod"] = "1533530-Bounties Expanded.mod",   // Jaffe, The Skeleton Who Dismembers Little Boys -> Jaffe the Metal Rebel
        ["1533546-Bounties Expanded.mod"] = "1533539-Bounties Expanded.mod",   // The Pixie -> Pixie the Sprite
        ["1533550-Bounties Expanded.mod"] = "1533548-Bounties Expanded.mod",   // The Annihilator -> Halg the Annihilator
        ["1533553-Bounties Expanded.mod"] = "1533551-Bounties Expanded.mod",   // The Executioner -> Berj the Executioner
        ["2757464-Bounties Expanded.mod"] = "2757461-Bounties Expanded.mod",   // The Corrupt -> Kabe the Corrupt
        ["2757468-Bounties Expanded.mod"] = "2757463-Bounties Expanded.mod",   // The Greedy -> Jiri the Greedy
        ["2757469-Bounties Expanded.mod"] = "2757466-Bounties Expanded.mod",   // The Revolutionary -> Lenio the Revolutionary
        ["2757480-Bounties Expanded.mod"] = "2757478-Bounties Expanded.mod",   // The Land Burner -> Yancy the Land Burner
        ["2757483-Bounties Expanded.mod"] = "2757481-Bounties Expanded.mod",   // The Cleanser -> Harold the Cleanser
        ["2757486-Bounties Expanded.mod"] = "2757484-Bounties Expanded.mod",   // The Fixer -> Ratish the Fixer
        ["2757489-Bounties Expanded.mod"] = "2757487-Bounties Expanded.mod",   // The Flayer -> Erik the Flayer
        ["2757492-Bounties Expanded.mod"] = "2757490-Bounties Expanded.mod",   // The Stalker -> Stan the Stalker
        ["2757495-Bounties Expanded.mod"] = "2757493-Bounties Expanded.mod",   // Sabrehorn -> Denisova Sabrehorn
        ["2757498-Bounties Expanded.mod"] = "2757496-Bounties Expanded.mod",   // The Basher -> Cerell the Basher
        ["1535103-Bounties Galore.mod"] = "1535179-Bounties Galore.mod",   // The Dragon of the West -> West Dragon
        ["1535148-Bounties Galore.mod"] = "1535146-Bounties Galore.mod",   // Fog King -> Fog King (?)
        ["1536556-Bounties Galore.mod"] = "1535857-Bounties Galore.mod",   // Zander the Coward -> Zander
        ["5033512-Universal Wasteland Expansion.mod"] = "5033476-Universal Wasteland Expansion.mod",   // The Drifter's Sergeant -> Samurai Sergeant /UCNAME/
        ["5033513-Universal Wasteland Expansion.mod"] = "5033478-Universal Wasteland Expansion.mod",   // The Clown Sergeant -> Samurai Sergeant /UCNAME/
        ["5033514-Universal Wasteland Expansion.mod"] = "5033481-Universal Wasteland Expansion.mod",   // The Sergeant Brat -> Samurai Sergeant /UCNAME/
        ["5033515-Universal Wasteland Expansion.mod"] = "5033480-Universal Wasteland Expansion.mod",   // The Sergeant of Opression -> Samurai Sergeant /UCNAME/
        ["5033516-Universal Wasteland Expansion.mod"] = "5033484-Universal Wasteland Expansion.mod",   // The Jaded High Paladin -> High Paladin /HNNAME/
        ["5033517-Universal Wasteland Expansion.mod"] = "5033486-Universal Wasteland Expansion.mod",   // The High Tooth Paladin -> High Paladin /HNNAME/
        ["5033518-Universal Wasteland Expansion.mod"] = "5033488-Universal Wasteland Expansion.mod",   // The Shielded High Paladin -> High Paladin /HNNAME/
        ["5033519-Universal Wasteland Expansion.mod"] = "5033490-Universal Wasteland Expansion.mod",   // The Blistered High Paladin -> High Paladin /HNNAME/
        ["5033522-Universal Wasteland Expansion.mod"] = "5033496-Universal Wasteland Expansion.mod",   // The Cursed Stick-Man -> Hive Prince /HIVNAME/
        ["5033523-Universal Wasteland Expansion.mod"] = "5033501-Universal Wasteland Expansion.mod",   // The Hundred Guardian Torch -> Hundred Guardian /SKNAME/
        ["5033524-Universal Wasteland Expansion.mod"] = "5033503-Universal Wasteland Expansion.mod",   // The Spineless Hundred Guardian -> Hundred Guardian /SKNAME/
        ["5033525-Universal Wasteland Expansion.mod"] = "5033504-Universal Wasteland Expansion.mod",   // The Pompous Hundred Guardian -> Hundred Guardian /SKNAME/
        ["2757460-Narko's Disciples.mod"] = "2757458-Narko's Disciples.mod",   // The Apostate -> Lyra the Apostate
        ["2757519-Bele'coz.mod"] = "2757517-Bele'coz.mod",   // The Belligerent -> Ungra the Belligerent
        ["2757477-Hook Rebels.mod"] = "2757475-Hook Rebels.mod",   // The Coastal Bandit -> Devon the Coastal Bandit
        ["2757474-Dune Rebels.mod"] = "2757472-Dune Rebels.mod",   // The Dunewalker -> Gerri the Dunewalker
        ["2757516-Shek Hunters.mod"] = "2757511-Shek Hunters.mod",   // The Tracker -> Max the Tracker
        ["2758118-Swamps Expanded.mod"] = "2757462-Swamps Expanded.mod",   // The Green Bandit -> Green Katana Boss
        ["2758119-Swamps Expanded.mod"] = "2757472-Swamps Expanded.mod",   // The Blue Bandit -> Blue Cleaver Boss
        ["5008193-Oni.mod"] = "5007661-Oni.mod",   // The Blue Ogre -> Blue Oni
        ["5132272-Dark Hive.mod"] = "5132232-Dark Hive.mod",   // Meep the Inquisitor Slayer -> Meep
        ["4999612-Strangers and Freaks.mod"] = "4999508-Strangers and Freaks.mod",   // "Doctor" Ludwig -> Ludwig
        ["5007315-Pizza_Time.mod"] = "5007314-Pizza_Time.mod",   // Big Tony -> Tony
        ["1535340-Danny Boy.mod"] = "1535099-Danny Boy.mod",   // Daniel -> Daniel
        ["2757422-Hill Bandits.mod"] = "2757331-Hill Bandits.mod",   // Hill Marauder King -> Hill Marauder King /NAME/
        ["2757417-Swamp Bandits.mod"] = "2757405-Swamp Bandits.mod",   // Swamp Ruffian King -> Swamp Ruffian King, /NAME/
        ["2758116-Northern Bandits Expanded.mod"] = "1533855-Northern Bandits Expanded.mod",   // The Bastard King -> Bastard King, /NAME/
        ["2758117-Northern Bandits Expanded.mod"] = "1533860-Northern Bandits Expanded.mod",   // The Deluged King -> Deluged King, /NAME/
        ["2759252-Bandits Expansion.mod"] = "2758399-Bandits Expansion.mod",   // The Desolate King -> Desolate Plunderer King, /NAME/
    };
}
