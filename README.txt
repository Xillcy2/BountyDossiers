Bounty Dossiers 0.1.10
Made for Meitou 0.48.0: the dossier draws its page and buttons again in the Meitou interface style, the figure on the dossier shows again, and likenesses are for sale again.

BOUNTY DOSSIERS - a code mod for Meitou (Kenshi)
================================================

EARLY VERSION (0.1.4): it has had offline checks and short tests in the game, but nobody has played a full game with it yet. Keep
a separate save.
NUE (Native UI Enhancement): opening the inventory while a dossier was open passed with NUE 0.2.2, Bounty Dossiers 0.1.3 and Meitou 0.25.1 nightly. An earlier combination crashed in the same sequence.

Barkeeps sell what they know about the people on "WANTED:" posters: where they are, how well they fight and what they look like.
The people on the posters are real people in the world, and each looks like their poster.


HOW IT WORKS
------------
- Right-click a wanted poster in your inventory or bag to open its dossier anywhere. The hover text reminds you how to open it.
- To buy information, bring the poster near a barkeep or enable Buy anywhere. Esc or the X closes the dossier.
- Until you know someone, their figure is only a black or blurred shape. Once you know what they look like, drag the figure to turn it.
- If another of your people gets the poster, the window follows them. While you drag the poster to someone, you can't buy anything.
  Dead people don't count. An animal, or someone who is unconscious, playing dead, carried, in bed, in a cage or on a pole, can show
  a poster but can't buy, or bring the picture up to date. Someone crawling or walking in shackles can.
- Open the Poster tab to read the full text once you know where the target is. Cold cases show their full text there immediately.
- There are three parts, always in this order: where they are, how well they fight, what they look like.
- Each part costs a share of the reward. Your shared money pays. If someone only leads raids, opening their poster tells you so for free.
- After buying a likeness, click a suspect. The target shows "Wanted" before their name in the character panel while they still have a bounty.
- What you buy stays as it was that day. Once you know what someone looks like, bringing their picture up to date is free.
- If a rumour about a town turns out to be wrong, you get back what you paid, or the rumour moves to another town for free.
- UPDATE RUMOUR: once you know where they are, a barkeep can sell you newer news, but only once the person exists. You can't
  buy it again within an hour of game time. It costs the same even if the news is the same.
- A stamp says when nothing is for sale: DEAD, CAPTURED, RECRUITED, NO BOUNTY or COLD TRAIL. If someone captured gets out,
  their poster opens again.


THE MAP
-------
- The world map shows a 1.5 km circle around the place someone was seen, and one around each town they are rumoured to be in
  (up to four). A ? after the name means there are several places. Point at the name to see how old the news is.
- When you bought the news, the person was somewhere in the circle, but not always in the middle. They can move afterwards.
  "Seen around" names the region in the middle of the circle, so they may have been just over its border.
- People who roam or only lead raids have no circle.
- A circle goes within 20 seconds of play when the person is dead, locked up or with you, and comes back if they get out.
  It stays when there is no bounty or the trail is cold.
- You see up to 40 circles at once, the newest news first. Zoom in to see the others.
- You can click and drag the map through the circles.


WITH QUEST LOG (2.2.0 or newer; you don't need it)
--------------------------------------------------
- Until you know where someone on a poster is, Quest Log doesn't show it either, in any of that person's entries: no town, pin,
  nearby message, town plan dot or Alt outline. It says "Ask a barkeep" instead.
- Quest Log catches up within about 5 seconds of play, but not while the game is paused.
- Once you know, Quest Log works as usual. It can show exactly where a loaded person is, which is more than the circle does.
- Some places can't be bought: on a cold trail, or when someone was dead, captured, with you or without a bounty before you knew
  where they were. Quest Log doesn't show those either.
- Quest Log still lists people as usual. A new name after you find a town can be a hint. So can its message that a tracked
  person is dead, because it only comes when the body is near.
- You can't turn this off while you use both mods.


SETTINGS (Esc > Settings > Mods > Bounty Dossiers)
--------------------------------------------------
  Location, strength and likeness: a percent of the reward (1, 3 and 5) and the least each costs (100, 300 and 500).
  Update rumour: 0.5% of the reward, and at least 50.
  Barkeep range: 10 to 100 metres. (30)
  Buy anywhere: no barkeep needed. (Off)
  Circles on the map. (On)


GOOD TO KNOW
------------
- Not every poster has a person the mod can be sure of: pairs, groups, beasts and people who are not unique are cold cases.
- Bounties under c.10,000 run out, as in the game (c.7,000 lasts about 12 days after the person appears). Then nothing is for sale.
- Some people cannot be shown before they exist. For them, the last part has to wait until they do.
- Before someone exists, their reward is never certain.
- Their clothes can have other colours after a load, if the clothes have no colour of their own.
- Someone who was made before you added the mod can get a new face once, if the game makes them again.
- During a trade, right-clicking a poster opens it. Shift + right-click sells it, and so does dragging it to the trader.
- With another person's inventory, storage, a machine or a body open, a right click follows the game's own rule. With only your own
  inventory and bag open, it opens the poster, so drag the poster to move it between them.
- On a Mac, the figure can't be shown, so the last part (what they look like) isn't for sale.
- The window's text is in English. Names come from the game, in your language.
- Another mod that also uses right-clicks on posters: put Bounty Dossiers below it in the mod list. Posters it already uses are left alone.
- What you know is kept in your save. Removing the mod is safe: it adds no records or items.


REQUIREMENTS AND INSTALL
------------------------
Requires the newest Meitou (built and tested on 0.48.0; needs 0.48.0 or newer). No other mod is needed. With Quest Log 2.4.0, successful dossier purchases can add bounties to the journal.
Source https://github.com/Xillcy2/BountyDossiers
