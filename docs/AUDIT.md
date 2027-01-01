# Audit log

## 2027-01-01, version 0.3.1.0, fixed in 0.3.2.0

Full passes over the plugin and the server, each after the first by a fresh reader, until one came back clean (pass 15).

| Pass | Problem | Fix |
|---|---|---|
| 1 | vnavmesh can't call off a route it's still working out, so the character set off after Stop. | `Brakes` stops again once the route arrives. |
| 1 | Things friends added during a trip counted as "can't be bought" and were hunted instead. | `Shopper.sentFor`: only a trip that fell short of its own target counts as failed. |
| 1 | If a friend said they'd get your fish's bait, the kitty started crafting for everyone. | Fish without bait wait for you (`NeedsYou`). |
| 1 | Losing GatherBuddy Reborn during a hunt kept the character travelling and hid the message. | Travel stops too. |
| 1 | A list that ended while crafting was saved without what had just been made, and the link kept reconnecting. | `SharedList.Copy` and `End`. |
| 1 | Typed amounts on a shared list were lost when a friend changed something. | Kept apart until done. |
| 1 | Starting the kitty while a shared list was being made lost that list without a word. | It can't start until the list is open. What gets shared is fixed when you click. |
| 1 | "I'll get the rest" also ticked your own bait. An unexpected network error could end reconnecting for good. | Fixed. |
| 2 | GatherBuddy Reborn says "completed" when it gives up (no gearset, no dark matter), and everything was crossed off. | `CraftTally` goes by what came in. |
| 2 | Gear in the armoury chest wasn't counted after stopping, because GatherBuddy Reborn doesn't look there. | KittyKart counts for itself. |
| 2 | A hunt that began during a fight, or with a shop still open, never set off. | The hunter waits, then goes. |
| 2 | Quick clicks on + could get lost. Caused by the pass 1 fix. | The new amount shows right away. |
| 3 | Shared bars stood still during your own trip. | Planned again during trips. |
| 3 | A shared list that ended while the game was closed left no copy. | The list is saved as last seen. |
| 3 | Collectables handed in during crafting looked unmade. Caused by the pass 2 fix. | Counted all through the run. |
| 3 | Reloading KittyKart during a trip left GatherBuddy Reborn running on its own. | Trips stop on unload. Crafting still carries on. |
| 4 | Server: a tampered client could report an impossible item id, and the list no longer loaded for anybody. | The id is checked. Needs the server deployed again. |
| 5 | Quick clicks on + still got lost when the server answered slowly. | `SharedList.QuantityOf` counts on from your own last click for 3 seconds. |
| 5 | A tampered client could add a recipe that doesn't exist. Nobody could see or remove it, and it blocked crafting. | Shown as "Unknown recipe", with its x. |
| 5 | An ingredient on the list could be crossed off unmade when the thing it goes into was finished. | That guess is gone. Only what came in counts. |
| 6 | Fishing for two kinds of fish hung forever when only one bait ran out. | One bait running out stops the trip. |
| 7 | When GatherBuddy Reborn lost a crafting run (a crash, an update), what it had already made wasn't crossed off. | The notes know what came in. |
| 7 | On a slow connection, the server's echo of an old bag count replaced the new one, and the kitty went hunting again. | Your own count stays. |
| 7 | Sunrise Tellin, which miners gather, was left to you on shared lists. | Only real fish count as fish. |
| 8 | On shared lists, gear you wore or kept in the armoury chest counted as an ingredient, but crafting refused to use it. | Only bags count. |
| 9 | When the last thing turned up in a duty, a fight or a menu, crafting started right there. | It waits until you're free (`MoveOn`). |
| 9 | Gear bought as an ingredient can land in the armoury chest, and the kitty didn't say why it kept waiting. | The row tells you to move it. |
| 10 | When GatherBuddy Reborn refused to gather something (gear with too little perception), it and the kitty waited forever. | The kitty stops and tells you after 15 seconds. |
| 11 | "Repair gear" and "Extract materia" did nothing. GatherBuddy Reborn takes those settings but only uses its own. | Both switches are gone. The settings say where to find them. |
| 11 | Leaving a shared list while reconnecting could put you back on it, as "(away)". | A connection that isn't open yet is dropped at once. |
| 12 | After skipping a hunt, pressing Go! on it hid why a trip failed. | Travel messages show while the kitty waits for you too. |
| 12 | "Craft it all!" refused normal-quality ingots with "Use HQ ingredients" on, without saying why. | It mentions the setting. |
| 13 | While the kitty waited for you, a fish whose bait it could buy kept it waiting forever (from the first fix for pass 1's bait problem). | Bait it can buy isn't yours to get. |
| 14 | One item whose vendor GatherBuddy Reborn can't reach ended every shopping trip, and nothing after it ever ran. | That item is handed to you, and the rest goes on (`SkippedSome`). |
| 14 | Without a connection, crafts you'd finished for a shared list still showed as not made, and their ingredients as missing. | They count straight away. |

Left as it is: with both an ingot and a sword made from ingots on the list, a run stopped halfway crosses off the ingots made for the sword as the ones you asked for. GatherBuddy Reborn doesn't say what a craft was for.

Nothing here has been tried in the game yet (see TESTING.md, 25 to 31).

## 2026-12-31, version 0.3.0.0, fixed in 0.3.1.0

Read all of the plugin and the server, and confirmed each problem by running the real code before fixing it.

| # | Problem | Fix |
|---|---|---|
| 1 | On a shared list, bags are counted every 3 seconds. A trip that ended in between looked like it got nothing, so the kitty went hunting for things it had just bought (35 of 60 simulated trips). | `Shopper` waits for a fresh count (`CountedSince`). Now 0 of 60. |
| 2 | Ingredients used up while crafting for everyone looked missing until the run ended, so friends collected them again. | `SharedList` keeps reporting what the crafter started with until the run ends. |
| 3 | Leaving or ending a list while offline never reached the server. | `Farewell` keeps trying, and is saved with the settings. |
| 4 | Error messages stayed until the next reconnect. | They go away after 10 seconds. |
| 5 | A finished craft refused by a busy server wasn't sent again until a reconnect. One sent right behind `hello` got the player removed. | Sent again every 10 seconds, and never before the server answers `hello`. The server also waits for `hello` to finish. |
| 6 | Sharing more than 100 things made an empty list and said "Bad entries". | The plugin says so before sharing, and the server's message is clear. |
| 7 | Anybody could make lists without limit, and mistyped codes left an empty table behind for good. | Rate limits per internet address, and tables are only made for real lists. |

Checked and fine: GatherBuddy Reborn 7.5.8.40 has the same IPC, reconnecting, ownership, saved lists, and the released files.

Still open: nothing here has been tried in the game yet (see TESTING.md, 22 to 24).
