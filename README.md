# Stash Affinities

A LocalExile mod for Path of Exile 3.29: your own stash tab affinities. A rule says which items it takes and which tabs they
go to when you Ctrl+click them. When an item fits several rules, the lowest priority number wins: 0 is tried first.

## Rules

Open the editor with **Affinities** beside the stash (or the overlay's MODS tab). A rule takes an item that meets all of its
conditions; for "or", tick several values, use a **Count**, or make another rule for the same tab. If its first tab has no room, the next one is
tried, then the next rule, then the game's own choice.

- **Search or regex**: as the stash's search box. Words must all be there, `"quotes"` keep words or a regex together, `!` means
  without. It reads the item's lines: name, base, rolls, sockets (`"-.-.-.-.-"` is a six-link), influence... The second search
  also has a line for each affix, such as `Prefix: Merciless, Tier 1`: search it with `"Merciless, Tier 1"`.
- **Picked from lists**, by the game's own ids: item class, base type, unique, gem, rarity, influence (any, all, exactly),
  gem kind (normal, Vaal, transfigured, Awakened...) and tag, affix and tier, modifier value, where an enchantment came from
  (Tailoring Orb, Labyrinth...), base tag, the game's own affinity.
- **Numbers**: item level, quality, base defence percentile, links, sockets and colours, gem level, map tier, quantity and pack size, requirements (level included), defences,
  DPS (all, physical, elemental), modifiers (total, prefixes, suffixes, and open ones)...
- **Yes or no**: corrupted, fractured, synthesised, mirrored, crafted, veiled, identified, Foulborn, any item...
- **Legacy modifier**: an affix nothing gives any more, a value the modifier can no longer roll, or a unique from before its
  modifiers or base changed.
- **Unobtainable**: demigod items, uniques of prophecy and other gone leagues, retired bases. Apart from demigod
  and other prize items, what this server still gives out does not count.
- **Count**: holds conditions of its own and takes the item when enough of them are met: "at least 2", or "between 1 and 3" for
  a minimum and a maximum. "At least 1" is an "or"; "at most 0" is none of them. A count cannot hold another.

**Show where your items would go** tries the rule on what you carry (not whether the tab has room), and says which condition an item misses.

Rules made with version 1.0, where the highest number won, keep their order: they are numbered anew, 10, 20, 30...

Rules are saved with the stash, so each account and league has its own; a guild stash's are shared, and changed by those who may
manage it. Copy and Paste rules move them between stashes, through the clipboard.

`/affinities` lists the rules in chat, `/affinities test` tries them, `/affinities on|off <number>` turns one on or off.

## Install

You need [Waypoint](https://github.com/LocalExile/Waypoint) and LocalExile 0.9.0-beta or newer.

1. Close Path of Exile and stop LocalExile.
2. In Waypoint, open **Settings** and find **LECE (LocalExile Client Extender)**. If it isn't installed yet, click
   **Install & enable LECE**. The rules work without it; the editor needs it.
3. Open **Mods**, then the **Browse** tab. Click the **⋮** button and choose **Add repository…**
4. Paste this address and confirm. Waypoint warns you that the repository isn't an official one.

   ```
   https://github.com/Pyrolyzed/localexile-stash-affinities
   ```

5. Find **Stash Affinities** in the list and click **Install**, then start the game from Waypoint.

Or download the zip from the [latest release](https://github.com/Pyrolyzed/localexile-stash-affinities/releases/latest), extract it
into a new folder named `stashaffinities`, and pick that folder with **My Mods**, **⋮**, **Install from folder…**

To build it yourself: `.\build.ps1 -LocalExile <LocalExile folder>` (.NET 10 SDK), which makes `out\stashaffinities`.

The editor is drawn in the game's own font, read from your client, and Everforest's colours.

## QoL's Deposit All

Quality of Life's **Deposit All** picks tabs itself. To make it follow the rules first, with both mods installed:

```powershell
powershell -ExecutionPolicy Bypass -File qol-patch\patch-qol.ps1 -LocalExile <LocalExile folder>
```

It adds a step to the installed `qol\QolStash.cs` (made for QoL 2.0.5); `-Remove` takes it out. Run it again after updating or
reinstalling QoL. A running LocalExile reloads QoL by itself.

Items no rule takes go where QoL sends them, and what QoL keeps in the inventory stays there. Another mod's tabs for Ctrl+click
(Pyro's Tweaks' Foulborn affinity) count too, and `/qol deposit` in chat puts what is left in the tab shown when it was typed.

## Limits

- Ctrl+click only: dragging an item, and other mods' own stash features, do not follow the rules (QoL's Deposit All does with the patch above; its auto-stash of dropped currency does not).
- Special tabs still take only their own items.
- What an unidentified item has is not known to a rule: neither "has" nor "does not have" an affix is met. A search with `!`
  is, since the item's text says nothing of it; add **Identified: yes**.
- Item text is English. Tinctures, relics and most heist gear are worded by the game's internal stat names. It leaves out descriptions, and what contracts, blueprints and logbooks list.
- Legacy does not look at enchantments, old implicits, affixes of maps, veiled and fossil affixes, the values of flasks, or what a unique flask or map lacks. Reflected, and corrupted unique, items may
  have values a little beyond the usual, so a legacy value just past the range is missed on them.
- Unobtainable goes by a list made for 3.29 (names from the [Path of Exile Wiki](https://www.poewiki.net)).
- A count, legacy, unobtainable or total modifiers condition switches its rule off in version 1.1.0 or older.
- The Currency Exchange can still sell a few currencies and cards that count as unobtainable.
- Since 1.2.0, "not" on a number of prefixes, suffixes or open ones no longer takes unidentified items.
- A regex that keeps taking too long rests for ten seconds at a time; its rule takes nothing meanwhile.

## License

Public domain, under the [Unlicense](LICENSE).
