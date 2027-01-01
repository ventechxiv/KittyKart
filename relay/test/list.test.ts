import { beforeEach, describe, expect, it } from "vitest";
import { cleanName, Conn, DELETE_AFTER_MS, MAX_ENTRIES, MAX_MEMBERS, RATE_MAX, SharedListRoom, Store } from "../src/list";

class MemoryStore implements Store {
  data = new Map<string, string>();
  get<T>(k: string) { const v = this.data.get(k); return v === undefined ? null : (JSON.parse(v) as T); }
  put(k: string, v: unknown) { this.data.set(k, JSON.stringify(v)); }
  delete(k: string) { this.data.delete(k); }
  list<T>(p: string) { return [...this.data].filter(([k]) => k.startsWith(p)).map(([, v]) => JSON.parse(v) as T); }
  clear() { this.data.clear(); }
}

class Socket implements Conn {
  member: number | null = null;
  open = true;
  got: any[] = [];
  setMember(id: number | null) { this.member = id; }
  send(text: string) { this.got.push(JSON.parse(text)); }
  close() { this.open = false; }
  last(t: string) { return this.got.filter((m) => m.t === t).at(-1); }
}

const key = (who: string) => who.padEnd(40, "x");
let store: MemoryStore, sockets: Socket[], room: SharedListRoom, now: number;
const wake = () => new SharedListRoom(store, { now: () => now, hash: async (t) => `h(${t})`, connections: () => sockets.filter((s) => s.open) });
const say = (s: Socket, msg: object) => room.onMessage(s, JSON.stringify(msg));
async function join(name: string, socket = new Socket()) {
  if (!sockets.includes(socket)) sockets.push(socket);
  await say(socket, { t: "hello", v: 1, key: key(name), name });
  return socket;
}

beforeEach(() => {
  [store, sockets, now] = [new MemoryStore(), [], 1_000_000];
  room = wake();
  room.create();
});

describe("shared list", () => {
  it("shows everybody the list and each other's items as they change", async () => {
    const miso = await join("Miso");
    await say(miso, { t: "add", entries: [{ r: 100, q: 2 }, { r: 200, q: 1 }] });
    const tofu = await join("Tofu");
    expect(tofu.last("state")).toMatchObject({ you: 2, entries: [{ r: 100, q: 2, m: 0 }, { r: 200, q: 1, m: 0 }] });
    expect(miso.last("member").member).toMatchObject({ name: "Tofu", online: true, owner: false });
    await say(tofu, { t: "have", items: { 5: 12, 6: 0 } });
    expect(miso.last("member").member).toMatchObject({ id: 2, have: { 5: 12 } });
  });

  it("keeps everything when the server sleeps, and what people had when they go offline", async () => {
    const miso = await join("Miso"), tofu = await join("Tofu");
    await say(miso, { t: "add", entries: [{ r: 100, q: 2 }] });
    await say(tofu, { t: "have", items: { 5: 12 } });
    room = wake();
    tofu.open = false;
    room.onClose(tofu);
    expect(miso.last("member").member).toMatchObject({ name: "Tofu", online: false, have: { 5: 12 } });
    const again = await join("Tofu");
    expect(again.last("state").you).toBe(2);
    expect(again.last("state").members).toHaveLength(2);
  });

  it("counts a crafting result once, even when it's sent again", async () => {
    const miso = await join("Miso");
    await say(miso, { t: "add", entries: [{ r: 100, q: 5 }] });
    for (let i = 0; i < 2; i++) await say(miso, { t: "made", op: "a", items: [{ r: 100, n: 2 }, { r: 999, n: 1 }] });
    expect(miso.last("entries").entries).toEqual([{ r: 100, q: 5, m: 2 }]);
    expect(miso.got.filter((m) => m.t === "ok")).toHaveLength(2);
    await say(miso, { t: "made", op: "b", items: [{ r: 100, n: 50 }] });
    expect(miso.last("entries").entries[0].m).toBe(5);
    await say(miso, { t: "add", entries: [{ r: 100, q: 1 }] });
    expect(miso.last("entries").entries).toEqual([{ r: 100, q: 1, m: 0 }]);
  });

  it("lets one kitty call an item, and frees it when they're away", async () => {
    const miso = await join("Miso"), tofu = await join("Tofu");
    await say(miso, { t: "claim", items: [5, 6], on: true });
    await say(tofu, { t: "claim", items: [5, 7], on: true });
    expect(miso.last("member").member).toMatchObject({ id: 2, claims: [7] });
    miso.open = false;
    room.onClose(miso);
    await say(tofu, { t: "claim", items: [5], on: true });
    const back = await join("Miso");
    expect(back.last("state").members.map((m: any) => m.claims)).toEqual([[6], [7, 5]]);
  });

  it("edits entries, and never drops below what's made", async () => {
    const miso = await join("Miso");
    await say(miso, { t: "add", entries: [{ r: 100, q: 5 }, { r: 200, q: 1 }] });
    await say(miso, { t: "made", op: "a", items: [{ r: 100, n: 3 }] });
    await say(miso, { t: "set", r: 100, q: 1 });
    expect(miso.last("entries").entries[0]).toEqual({ r: 100, q: 3, m: 3 });
    await say(miso, { t: "clear" });
    await say(miso, { t: "drop", r: 200 });
    await say(miso, { t: "drop", r: 200 });
    expect(miso.last("entries").entries).toEqual([]);
  });

  it("only lets the owner end it, and passes ownership on", async () => {
    const miso = await join("Miso"), tofu = await join("Tofu"), mochi = await join("Mochi");
    await say(tofu, { t: "close" });
    expect(tofu.last("error").code).toBe("invalid");
    await say(miso, { t: "leave" });
    expect(tofu.last("gone")).toEqual({ t: "gone", id: 1 });
    await say(tofu, { t: "close" });
    expect(mochi.last("error").code).toBe("closed");
    expect(store.data.size).toBe(0);
    expect((await join("Late")).last("error").code).toBe("not_found");
  });

  it("deletes the list when the last kitty leaves, or after 30 quiet days", async () => {
    const miso = await join("Miso");
    now += DELETE_AFTER_MS;
    expect(room.expire()).toBe(false); // Still connected.
    miso.open = false;
    room.onClose(miso);
    now += DELETE_AFTER_MS;
    expect(room.expire()).toBe(true);
    room.create();
    await say(await join("Tofu"), { t: "leave" });
    expect(store.data.size).toBe(0);
  });

  it("can forget somebody who's away, but not somebody who's here", async () => {
    const miso = await join("Miso"), tofu = await join("Tofu");
    await say(miso, { t: "forget", id: 2 });
    expect(miso.last("error").message).toContain("Tofu");
    tofu.open = false;
    room.onClose(tofu);
    await say(miso, { t: "forget", id: 2 });
    expect(miso.last("gone")).toEqual({ t: "gone", id: 2 });
    expect((await join("Tofu")).last("state").you).toBe(3);
  });

  it("replaces an old connection of the same kitty", async () => {
    const first = await join("Miso"), second = await join("Miso");
    expect([first.open, second.open]).toEqual([false, true]);
    room.onClose(first);
    expect(second.got.filter((m) => m.t === "member" && !m.member.online)).toEqual([]);
  });

  it("lets messages right behind the hello wait for it", async () => {
    await say(await join("Miso"), { t: "add", entries: [{ r: 100, q: 5 }] });
    const back = new Socket();
    sockets.push(back);
    const hello = say(back, { t: "hello", v: 1, key: key("Miso"), name: "Miso" });
    await say(back, { t: "made", op: "a", items: [{ r: 100, n: 2 }] });
    await hello;
    expect(back.open).toBe(true);
    expect(back.got.map((m) => m.t)).toEqual(["state", "entries", "ok"]);
  });

  it("says so when a list is too long", async () => {
    const miso = await join("Miso");
    await say(miso, { t: "add", entries: Array.from({ length: MAX_ENTRIES + 1 }, (_, i) => ({ r: i + 1, q: 1 })) });
    expect(miso.last("error").message).toContain(`${MAX_ENTRIES} things`);
  });

  it("turns away bad messages without breaking the list", async () => {
    const miso = await join("Miso");
    await say(miso, { t: "add", entries: [{ r: 100, q: 5 }] });
    const bad = [{ t: "add", entries: [{ r: 1, q: -1 }] }, { t: "add", entries: [null] }, { t: "have", items: { __proto__: 1, x: 1 } }, { t: "have", items: { 5: 1.5 } }, { t: "have", items: { 9999999999: 1 } }, { t: "claim", items: ["5"], on: true }, { t: "made", items: [] }, { t: "nope" }];
    for (const msg of bad) await say(miso, msg);
    await room.onMessage(miso, "{");
    await room.onMessage(miso, "null");
    expect(miso.got.filter((m) => m.t === "error")).toHaveLength(bad.length + 2);
    const late = new Socket();
    sockets.push(late);
    await say(late, { t: "add", entries: [{ r: 1, q: 1 }] });
    expect(late.last("error").code).toBe("not_member");
    const old = new Socket();
    sockets.push(old);
    await say(old, { t: "hello", v: 2, key: key("x"), name: "x" });
    expect(old.last("error").code).toBe("version");
    expect((await join("Tofu")).last("state").entries).toEqual([{ r: 100, q: 5, m: 0 }]);
  });

  it("limits members and speed, and cleans names", async () => {
    for (let i = 0; i < MAX_MEMBERS; i++) await join(`Cat ${i}`);
    expect((await join("One too many")).last("error").code).toBe("full");
    for (let i = 0; i < RATE_MAX; i++) await say(sockets[0], { t: "clear" });
    expect(sockets[0].last("error").code).toBe("busy");
    expect([cleanName("  Miso\n\u202Eoops "), cleanName(5), cleanName("🐈".repeat(40))]).toEqual(["Miso oops", "Kitty", "🐈".repeat(24)]);
  });
});
