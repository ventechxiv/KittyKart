# In-game checks

The plugin loads and its window opens in game without errors. None of the checks below have been reported yet. The list logic is unit tested, and item sources were checked against the real game files.

1. `/kittykart` opens. Search, add, change amounts and remove. The theme and kitty can be changed.
2. With GatherBuddy Reborn on, ingredients appear in the right sections with correct counts.
3. An item needing a monster drop: **Map** flags the right place, and **Go!** teleports, mounts and flies there.
   Try one flying zone, one zone without flying, and one spot under a roof or on a layered map.
4. **Next spot** changes place. **Stop** stops the movement at once.
5. A small full run: one vendor item and one gathered item, through to the finished craft being crossed off.
6. A run with a monster drop: it moves on by itself after the last drop, including when you're still in combat.
7. **Stop** in the middle of crafting crosses off only what was made.
8. Reload the plugin while crafting: it picks the run up again.
9. A rod fish without its bait in your bag: the kitty buys bait, fishes, then moves on to crafting by itself.
10. A spearfishing item, and stopping in the middle of fishing.
11. With GatherBuddy Reborn's fishing opt-in off, the fish moves to "You'll need to fetch" with an explanation.

### Shared lists (0.2.0.0, needs the server deployed)

12. Share a list and join it from a second PC. Both show the same amounts, and picking something up shows on the other within
    a few seconds, with the name and "+1".
13. Teleporting and logging out never make your counts drop to zero for the others.
14. Tick two gatherable items and press "Get what I ticked!": only those are fetched, and it stops once it has what was missing when it set off.
15. Trade everything to one player. "Craft it all!" crafts, and it's crossed off for both.
16. Reload the plugin while on a shared list: it reconnects as the same player.
17. Leave: your own list is back, unchanged.

### Saved lists (0.3.0.0)

18. Your list from before the update is still there, as "My list".
19. Make a second list, switch back and forth, and restart the game: both keep their items, amounts and progress.
20. Rename and delete. Deleting the last one leaves an empty "My list".
21. Leave a shared list with "Save what's left and leave": the copy is in the drop-down.

### Shared list fixes (0.3.1.0)

22. Tick something that's both sold and dropped by monsters, such as Animal Hide, and press "Get what I ticked!": the kitty
    buys it and stays put.
23. While one player crafts for everyone, the other one's list keeps saying "Collected".
24. Turn off the internet, leave a shared list, and turn it back on: you disappear from the other player's list.

### Audit fixes (0.3.2.0)

25. Press **Go!** for a monster far away in a flying zone, then **Stop** the moment you've mounted up: you stay put.
26. Two different monster drops on one list, and get the last of the first one while something else is still hitting you: the
    kitty travels to the second one after the fight.
27. Put something on the list for a job without a gearset: it isn't crossed off, and the kitty says it's not finished.
28. Craft a few pieces of gear and press **Stop** halfway: the finished ones are crossed off.
29. Shared list: the bars move while your kitty is gathering. Click **+** five times quickly: it goes up by five for both of you.
30. Close the game while on a shared list, have the owner end it, and start again: what's left is with your lists.
31. Put something on the list from a vendor in a zone you haven't unlocked, plus something to gather: the kitty gathers, then leaves the vendor item to you.

## Self-audit, 2026-12-22

- GatherBuddy Reborn skips recipes with missing ingredients, so crafting is only started once nothing is missing.
- An item a vendor can't supply is tried once, then handed to the player, so it can't loop on buying.
- GatherBuddy Reborn never casts without the right bait and doesn't report it, so bait is bought before the trip, and the
  trip is stopped a minute after the bait runs out. It never buys more by itself, so a rare fish can't drain your gil.
- Travel always stops before GatherBuddy Reborn starts, so two things never steer at once.
- Spawn data has no reliable height. The ground is searched from the sky down, so layered zones may pick the wrong level.
  Heading for the first real monster in sight makes up for some of that.
