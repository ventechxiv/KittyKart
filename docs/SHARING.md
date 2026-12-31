# Shared lists

Players on a shared list connect to a small server (`relay/`), a Cloudflare Worker with one Durable Object per list. It
keeps the list and passes on what everybody has. Each plugin works out what's still needed by itself
(`Core/TeamNeeds.cs`), from the same shared numbers, so everybody sees the same answer.

## Deploying the server

It runs on Cloudflare's free plan, next to LootKitty's. Do this from `relay/`, with your own Cloudflare login:

```powershell
npm.cmd install
npx.cmd wrangler login
npx.cmd wrangler deploy
```

It should print `https://kittykart-relay.lootkitty.workers.dev`. If it prints something else, put that in
`ShareServer.Address` in `KittyKart/Core/ShareLink.cs`. Opening the address in a browser should show
`{"service":"kittykart-relay","protocol":1}`. Deploy again after changing `relay/`. Lists survive that.

The free plan has a daily limit, shared with LootKitty. If it's ever reached, sharing stops until midnight UTC. So that
nobody can use it up alone, each internet address can make 10 lists and connect 60 times a minute (`wrangler.toml`).
Cloudflare counts this in each of its locations separately, so it slows down abuse rather than ruling it out.

## Testing without deploying

`npm.cmd test` in `relay/` runs the server's own tests. For eight pretend players against the real server code, run
`npm.cmd run dev` there, then in another terminal, from the plugin's folder:

```powershell
$env:KITTYKART_RELAY = "http://127.0.0.1:8788"; dotnet test --project tests/KittyKart.Tests
```

## What the server keeps

The list, and for each player: the name they typed, how many of the list's ingredients they have, what they ticked, and a
hash of a random key that lets them reconnect as themselves. A list is deleted when it's ended, when the last player
leaves, or after 30 days without use.

## Messages

`POST /v1/lists` makes a list and answers `{"code"}`. `GET /v1/lists/<code>/ws` opens its WebSocket. All messages are JSON.

| Plugin sends | Meaning |
|---|---|
| `hello {v, key, name}` | First message, also after reconnecting |
| `add {entries: [{r, q}]}` | Make more of recipe `r` |
| `set {r, q}`, `drop {r}`, `clear` | Change an amount, remove one, remove finished ones |
| `made {op, items: [{r, n}]}` | Crafted these. Sent again every 10 seconds until answered with `ok {op}`, but only counted once |
| `have {items: {id: count}}` | Everything this player has, replacing what was sent before. While crafting, what they started with |
| `claim {items, on}` | "I'll get this". First come, first served, unless the other player is away |
| `forget {id}` | Remove a player who's away |
| `leave`, `close` | Leave, or end the list (owner only) |

Leaving uses a connection of its own (`Core/Farewell.cs`) that keeps trying, even after a restart, until the server has
heard it.

The server sends `state` after `hello`, then `entries`, `member` and `gone` whenever something changes, and
`error {code, message}`. Texts `ping` and `pong` keep the connection alive without waking the server.
A change that breaks older plugins needs a new `v`.
