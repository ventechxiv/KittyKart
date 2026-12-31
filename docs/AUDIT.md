# Audit log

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
