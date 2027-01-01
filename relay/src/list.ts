// One shared list: what to make, who's helping, and what everyone has. The messages are described in ../docs/SHARING.md.
// No Cloudflare APIs in here, so plain unit tests can run it. index.ts supplies the storage and the sockets.

export const PROTOCOL = 1;
export const MAX_FRAME = 32 * 1024;
export const MAX_ENTRIES = 100;
export const MAX_MEMBERS = 16;
export const MAX_ITEMS = 1000;
export const MAX_QUANTITY = 9999;
export const MAX_COUNT = 99_999_999;
export const RATE_WINDOW_MS = 10_000;
export const RATE_MAX = 40;
export const DELETE_AFTER_MS = 30 * 24 * 60 * 60 * 1000;
const DAY_MS = 24 * 60 * 60 * 1000;
const REMEMBERED_OPS = 64;

export interface Entry { r: number; q: number; m: number }
export interface Meta { nextId: number; owner: number | null; lastActive: number; ops: string[] }
export interface Member { id: number; keyHash: string; name: string; have: Record<string, number>; claims: number[] }

/** Small key-value storage. */
export interface Store {
  get<T>(key: string): T | null;
  put(key: string, value: unknown): void;
  delete(key: string): void;
  list<T>(prefix: string): T[];
  clear(): void;
}

/** A socket. The member id has to survive the server going to sleep, so index.ts keeps it with the socket. */
export interface Conn {
  member: number | null;
  setMember(id: number | null): void;
  send(text: string): void;
  close(code: number, reason: string): void;
}

export interface Env {
  now(): number;
  hash(text: string): Promise<string>;
  connections(): Conn[];
}

type Message = Record<string, unknown>;

const isInt = (v: unknown, min: number, max: number): v is number => typeof v === "number" && Number.isInteger(v) && v >= min && v <= max;
const isId = (v: unknown): v is number => isInt(v, 1, 0xffffffff);

export function cleanName(v: unknown): string {
  // Control and formatting characters could garble the list for everybody else.
  const name = typeof v === "string" ? [...v.replace(/[\p{C}\p{Zl}\p{Zp}]/gu, " ").replace(/\s+/g, " ").trim()].slice(0, 24).join("").trim() : "";
  return name || "Kitty";
}

export class SharedListRoom {
  private meta: Meta | null;
  private entries: Entry[];
  private readonly members = new Map<number, Member>();
  private readonly rate = new WeakMap<Conn, number[]>();
  private readonly greeting = new WeakMap<Conn, Promise<void>>();

  constructor(private readonly store: Store, private readonly env: Env) {
    this.meta = store.get<Meta>("meta");
    this.entries = store.get<Entry[]>("entries") ?? [];
    for (const m of store.list<Member>("member:")) this.members.set(m.id, m);
  }

  /** False if this code is already taken. */
  create(): boolean {
    if (this.meta) return false;
    this.meta = { nextId: 1, owner: null, lastActive: this.env.now(), ops: [] };
    this.store.put("meta", this.meta);
    return true;
  }

  /** When the list should be deleted if nobody touches it, or null if there is no list. */
  get expires(): number | null {
    return this.meta && this.meta.lastActive + DELETE_AFTER_MS;
  }

  /** True if the list was deleted. */
  expire(): boolean {
    if (this.meta && (this.env.now() < this.expires! || this.env.connections().some((c) => c.member !== null))) {
      if (this.env.now() >= this.expires!) this.touch(true);
      return false;
    }
    this.wipe();
    return true;
  }

  async onMessage(conn: Conn, text: string): Promise<void> {
    // Checking a key takes a moment, and whatever is right behind it has to wait.
    const greeting = this.greeting.get(conn);
    if (greeting) await greeting;
    if (!this.meta) return this.reject(conn, "not_found", "That list doesn't exist any more.");
    if (text.length > MAX_FRAME) return this.error(conn, "invalid", "Message too large");
    if (!this.allowed(conn)) return this.error(conn, "busy", "Too many changes at once. Give it a moment.");
    let msg: Message;
    try {
      msg = JSON.parse(text);
      if (typeof msg !== "object" || msg === null || Array.isArray(msg)) throw new Error();
    } catch {
      return this.error(conn, "invalid", "Not a message");
    }

    if (msg.t === "hello") {
      const hello = this.hello(conn, msg);
      this.greeting.set(conn, hello);
      return hello;
    }

    const me = conn.member === null ? undefined : this.members.get(conn.member);
    if (!me) return this.reject(conn, "not_member", "Say hello first");
    this.touch();
    switch (msg.t) {
      case "add": return this.add(conn, msg);
      case "set": return this.edit(conn, msg, (e) => { if (isInt(msg.q, 1, MAX_QUANTITY)) e.q = Math.max(msg.q, e.m, 1); });
      case "drop": return this.edit(conn, msg, (e) => { this.entries = this.entries.filter((x) => x !== e); });
      case "clear": this.entries = this.entries.filter((e) => e.m < e.q); return this.entriesChanged();
      case "made": return this.made(conn, msg);
      case "have": return this.have(conn, me, msg);
      case "claim": return this.claim(conn, me, msg);
      case "leave": return this.leave(conn, me);
      case "forget": {
        // For kitties who left without saying so. Their things would be counted forever.
        const gone = [...this.members.values()].find((m) => m.id === msg.id);
        if (gone && this.online(gone)) return this.error(conn, "invalid", `${gone.name} is still here.`);
        return gone && this.remove(gone);
      }
      case "close":
        if (this.meta.owner !== me.id) return this.error(conn, "invalid", "Only the kitty who shared the list can end it.");
        for (const c of this.env.connections()) this.reject(c, "closed", "The list was ended by the kitty who shared it.");
        return this.wipe();
      default: return this.error(conn, "invalid", "Unknown message");
    }
  }

  onClose(conn: Conn): void {
    const id = conn.member;
    if (id === null) return;
    conn.setMember(null);
    const m = this.members.get(id);
    if (m) this.broadcast({ t: "member", member: this.view(m) });
  }

  // ---- messages ----------------------------------------------------------------------------------------------------

  private async hello(conn: Conn, msg: Message): Promise<void> {
    if (msg.v !== PROTOCOL) return this.reject(conn, "version", "Please update KittyKart to use this shared list.");
    if (typeof msg.key !== "string" || msg.key.length < 32 || msg.key.length > 128) return this.reject(conn, "invalid", "Bad key");
    if (conn.member !== null) return this.error(conn, "invalid", "Already in");
    const keyHash = await this.env.hash(msg.key);
    if (!this.meta) return this.reject(conn, "not_found", "That list doesn't exist any more.");
    let me = [...this.members.values()].find((m) => m.keyHash === keyHash);
    if (!me) {
      if (this.members.size >= MAX_MEMBERS) return this.reject(conn, "full", `This list is full (${MAX_MEMBERS} kitties).`);
      me = { id: this.meta.nextId++, keyHash, name: "", have: {}, claims: [] };
      this.meta.owner ??= me.id;
      this.store.put("meta", this.meta);
      this.members.set(me.id, me);
    }
    const name = cleanName(msg.name);
    if (me.name !== name) {
      me.name = name;
      this.save(me);
    }
    // The same kitty reconnecting: the old socket may not have noticed that it's gone.
    for (const old of this.env.connections().filter((c) => c !== conn && c.member === me.id)) {
      old.setMember(null);
      old.close(4000, "replaced");
    }
    conn.setMember(me.id);
    this.touch();
    this.send(conn, { t: "state", you: me.id, entries: this.entries, members: [...this.members.values()].map((m) => this.view(m)) });
    this.broadcast({ t: "member", member: this.view(me) }, conn);
  }

  private add(conn: Conn, msg: Message): void {
    if (!Array.isArray(msg.entries)) return this.error(conn, "invalid", "Bad entries");
    if (msg.entries.length > MAX_ENTRIES) return this.error(conn, "invalid", `A shared list holds up to ${MAX_ENTRIES} things.`);
    const next = this.entries.map((e) => ({ ...e }));
    for (const e of msg.entries as Message[]) {
      if (!e || !isId(e.r) || !isInt(e.q, 1, MAX_QUANTITY)) return this.error(conn, "invalid", "Bad entries");
      const old = next.find((x) => x.r === e.r);
      if (!old) next.push({ r: e.r, q: e.q, m: 0 });
      else if (old.m >= old.q) [old.q, old.m] = [e.q, 0];
      else old.q = Math.min(MAX_QUANTITY, old.q + e.q);
    }
    if (next.length > MAX_ENTRIES) return this.error(conn, "invalid", `A shared list holds up to ${MAX_ENTRIES} things.`);
    this.entries = next;
    this.entriesChanged();
  }

  private edit(conn: Conn, msg: Message, change: (e: Entry) => void): void {
    const entry = this.entries.find((e) => e.r === msg.r);
    if (!entry) return this.send(conn, { t: "entries", entries: this.entries }); // Somebody else took it off already.
    change(entry);
    this.entriesChanged();
  }

  /** Has an id, because it's sent again after a lost connection and mustn't count twice. */
  private made(conn: Conn, msg: Message): void {
    if (typeof msg.op !== "string" || !msg.op || msg.op.length > 64 || !Array.isArray(msg.items) || msg.items.length > MAX_ENTRIES) return this.error(conn, "invalid", "Bad result");
    if (!this.meta!.ops.includes(msg.op)) {
      for (const i of msg.items as Message[]) {
        const entry = i && this.entries.find((e) => e.r === i.r);
        if (entry && isInt(i.n, 1, MAX_QUANTITY)) entry.m = Math.min(entry.q, entry.m + i.n);
      }
      this.meta!.ops = [...this.meta!.ops, msg.op].slice(-REMEMBERED_OPS);
      this.store.put("meta", this.meta);
      this.entriesChanged();
    }
    this.send(conn, { t: "ok", op: msg.op });
  }

  private have(conn: Conn, me: Member, msg: Message): void {
    const items = msg.items;
    if (typeof items !== "object" || items === null || Array.isArray(items)) return this.error(conn, "invalid", "Bad items");
    const all = Object.entries(items);
    if (all.length > MAX_ITEMS || !all.every(([id, n]) => /^[1-9]\d{0,9}$/.test(id) && isId(Number(id)) && isInt(n, 0, MAX_COUNT))) return this.error(conn, "invalid", "Bad items");
    me.have = Object.fromEntries(all.filter(([, n]) => (n as number) > 0)) as Record<string, number>;
    this.memberChanged(me);
  }

  private claim(conn: Conn, me: Member, msg: Message): void {
    if (!Array.isArray(msg.items) || msg.items.length > MAX_ITEMS || !msg.items.every(isId) || typeof msg.on !== "boolean") return this.error(conn, "invalid", "Bad claim");
    const wanted = new Set(msg.items as number[]);
    if (msg.on) {
      for (const other of this.members.values()) {
        if (other === me || !other.claims.some((i) => wanted.has(i))) continue;
        if (this.online(other)) {
          for (const i of other.claims) wanted.delete(i); // First come, first served.
        } else {
          // Somebody who's away shouldn't hold things up.
          other.claims = other.claims.filter((i) => !wanted.has(i));
          this.memberChanged(other);
        }
      }
      me.claims = [...new Set([...me.claims, ...wanted])].slice(0, MAX_ITEMS);
    } else {
      me.claims = me.claims.filter((i) => !wanted.has(i));
    }
    this.memberChanged(me);
  }

  private leave(conn: Conn, me: Member): void {
    conn.setMember(null);
    conn.close(1000, "bye");
    this.remove(me);
  }

  private remove(me: Member): void {
    this.members.delete(me.id);
    this.store.delete(`member:${me.id}`);
    if (this.members.size === 0) return this.wipe();
    if (this.meta!.owner === me.id) {
      this.meta!.owner = Math.min(...this.members.keys());
      this.store.put("meta", this.meta);
      this.memberChanged(this.members.get(this.meta!.owner)!);
    }
    this.broadcast({ t: "gone", id: me.id });
  }

  // ---- helpers -----------------------------------------------------------------------------------------------------

  private online(m: Member): boolean {
    return this.env.connections().some((c) => c.member === m.id);
  }

  private view(m: Member) {
    return { id: m.id, name: m.name, online: this.online(m), owner: this.meta!.owner === m.id, have: m.have, claims: m.claims };
  }

  private save(m: Member): void {
    this.store.put(`member:${m.id}`, m);
  }

  private memberChanged(m: Member): void {
    this.save(m);
    this.broadcast({ t: "member", member: this.view(m) });
  }

  private entriesChanged(): void {
    this.store.put("entries", this.entries);
    this.broadcast({ t: "entries", entries: this.entries });
  }

  private broadcast(msg: Message, except?: Conn): void {
    const text = JSON.stringify(msg);
    for (const c of this.env.connections()) if (c !== except && c.member !== null) c.send(text);
  }

  private send(conn: Conn, msg: Message): void {
    conn.send(JSON.stringify(msg));
  }

  private error(conn: Conn, code: string, message: string): void {
    this.send(conn, { t: "error", code, message });
  }

  private reject(conn: Conn, code: string, message: string): void {
    this.error(conn, code, message);
    conn.setMember(null);
    conn.close(4001, code);
  }

  /** Once a day is plenty, because every write counts against the free plan. */
  private touch(now = false): void {
    if (!now && this.env.now() - this.meta!.lastActive < DAY_MS) return;
    this.meta!.lastActive = this.env.now();
    this.store.put("meta", this.meta);
  }

  private wipe(): void {
    this.store.clear();
    this.meta = null;
    this.entries = [];
    this.members.clear();
  }

  private allowed(conn: Conn): boolean {
    const now = this.env.now();
    const recent = (this.rate.get(conn) ?? []).filter((t) => now - t < RATE_WINDOW_MS);
    recent.push(now);
    this.rate.set(conn, recent.slice(-RATE_MAX - 1));
    return recent.length <= RATE_MAX;
  }
}
