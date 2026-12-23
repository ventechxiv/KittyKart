# KittyKart

A kitty-themed grocery list for FINAL FANTASY XIV crafters. Write down what you want to make, press **Go shopping!**,
and the kitty works through it:

1. Buys what vendors sell for gil.
2. Takes you to the monsters that drop what's left. It teleports, mounts up and flies there. **You do the fighting.**
3. Goes fishing, rod or spear, and buys the bait first.
4. Waits while you fetch anything it can't, such as duty loot or traded items, and tells you where each one comes from.
5. Gathers the rest and crafts the whole list.

It carries on by itself as soon as the missing items are in your bag, and never starts crafting while something is missing.

This is an early version. It hasn't been through a full shopping trip in the game yet, so start with something small, and
please [report](https://github.com/ventechxiv/KittyKart/issues) what goes wrong.

## Installing

1. Start the game with [XIVLauncher](https://goatcorp.github.io/). Dalamud, the plugin system, comes with it.
2. In game, type `/xlsettings` and open **Experimental**. Under **Custom Plugin Repositories**, add these.
   Press **+** after each one, then save:
   - KittyKart: `https://raw.githubusercontent.com/ventechxiv/KittyKart/main/repo.json`
   - GatherBuddy Reborn: `https://raw.githubusercontent.com/FFXIV-CombatReborn/CombatRebornRepo/main/pluginmaster.json`
   - vnavmesh: `https://puni.sh/api/repository/veyn`
   - AutoHook, for fishing: `https://love.puni.sh/ment.json`
3. Type `/xlplugins`, then install **KittyKart** and the plugins below. Allagan Tools is in the normal plugin list.
4. Type `/kittykart`.

## What you need

- **GatherBuddy Reborn** does the buying, gathering and crafting. It can't run next to the original GatherBuddy.
- **vnavmesh** does the walking and flying.
- **AutoHook** is needed for fishing. You also have to turn on "Opt in to fishing data collection" in GatherBuddy
  Reborn, which uploads details of each fish you catch to its makers. KittyKart never turns that on for you.
- **Allagan Tools** is needed for buying from vendors.

You still need the right job levels, gear, and master and folklore books.

## Your lists

Click **New** to start another list, and pick one from the drop-down to switch. Every list is saved by itself, finished or
not, with what's already made. You can switch whenever the kitty isn't busy.

## Sharing a list

Click **Share or join a list**, then **Share my list**, and send your friends the code. They enter it in the same place.

- Everybody's bags count together, live. Point at a bar to see who has what.
- Tick what you'll get, then press **Get what I ticked!** The kitty fetches those for you.
- Trade everything to whoever is crafting. They press **Craft it all!**, and it's crossed off for everyone.
- When somebody goes offline, what they had still counts. Right-click their name to take them off the list.
- **Leave** can save what's left as one of your own lists. That copy is only yours.
- Up to 16 players. Leaving takes you back to your own list, which stays as it was.

Everyone with the code sees the name you type in and how many of the list's ingredients are in your bags, and can change
the list. That goes through KittyKart's server on Cloudflare, which forgets a list after 30 days without use. Nothing is
sent unless you share or join a list.

## Commands

| Command | What it does |
|---|---|
| `/kittykart` | Open or close the kart |
| `/kittykart go` | Go shopping |
| `/kittykart stop` | Stop everything |
| `/kittykart join ABCD-2345` | Join a shared list |
| `/kittykart changelog` | What's new |

`/kk` works too, for all of these.

## Good to know

- Fish that only bite at certain times or in certain weather can take a long wait. Ocean and Cosmic Exploration fish are
  yours to catch. Turn off **Catch fish** in the settings to do all the fishing yourself.
- A Versatile Lure in your bag replaces all other bait.
- The kitty only spends gil. Tomestone, scrip and gemstone trades are listed, but never bought for you.
- Monster locations come from a community list, so they're approximate. **Next spot** tries another one.

## Please note

Third-party tools are against the FINAL FANTASY XIV terms of service, and automated gathering and crafting is riskier than
most. Use this at your own risk, and stay at the keyboard while it runs.

## Building it yourself

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download), and to have started the game once with XIVLauncher.
Double-click `build.bat`, then add the path it prints under **Dev Plugin Locations** in `/xlsettings` > **Experimental**.

- Tests: `dotnet test --project tests/KittyKart.Tests`
- The sharing server: [docs/SHARING.md](docs/SHARING.md)
- Check item sources against your game files: `dotnet run --project tools/Probe -- "<game folder>/game/sqpack" "Gaja Hide"`

## Credits

Fish and bait data: [GatherBuddy Reborn](https://github.com/FFXIV-CombatReborn/GatherBuddyReborn) (Apache-2.0), converted by
`tools/FishData/fish.py`; its licence is in `KittyKart/Data/fish.LICENSE.txt`. Drop and spawn data: [LuminaSupplemental](https://github.com/Critical-Impact/LuminaSupplemental) (GPL-3.0).
Licence: GPL-3.0.
