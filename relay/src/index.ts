// The Worker, and the Durable Object that holds one shared list.
import { DurableObject } from "cloudflare:workers";
import { Conn, PROTOCOL, SharedListRoom, Store } from "./list";

export interface Env {
  LISTS: DurableObjectNamespace<SharedList>;
  NEW_LISTS: RateLimit;
  JOINS: RateLimit;
}

const ALPHABET = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
const json = (body: unknown, status = 200) => Response.json(body, { status });

function newCode(): string {
  let code = "";
  // 248 = 8 * 31, so every character is equally likely.
  while (code.length < 8) for (const b of crypto.getRandomValues(new Uint8Array(16))) if (b < 248 && code.length < 8) code += ALPHABET[b % 31];
  return code;
}

export default {
  async fetch(request: Request, env: Env): Promise<Response> {
    const path = new URL(request.url).pathname;
    // Keeps one connection from using up the free plan for everybody. The address isn't kept.
    const from = request.headers.get("CF-Connecting-IP") ?? "unknown";
    if (path === "/v1/lists" && request.method === "POST") {
      if (!(await env.NEW_LISTS.limit({ key: from })).success) return json({ error: "Too many new lists. Wait a minute." }, 429);
      for (let attempt = 0; attempt < 5; attempt++) {
        const code = newCode();
        if (await env.LISTS.get(env.LISTS.idFromName(code)).create()) return json({ code }, 201);
      }
      return json({ error: "Couldn't make a list" }, 503);
    }

    const socket = path.match(/^\/v1\/lists\/([A-Z2-9]{8})\/ws$/);
    if (socket) {
      if (request.headers.get("Upgrade") !== "websocket") return json({ error: "WebSocket needed" }, 426);
      if (!(await env.JOINS.limit({ key: from })).success) return json({ error: "Too many connections. Wait a minute." }, 429);
      return env.LISTS.get(env.LISTS.idFromName(socket[1])).fetch(request);
    }

    if (path === "/" || path === "/v1/health") return json({ service: "kittykart-relay", protocol: PROTOCOL });
    return json({ error: "Not found" }, 404);
  },
} satisfies ExportedHandler<Env>;

export class SharedList extends DurableObject<Env> {
  private readonly room: SharedListRoom;
  private readonly conns = new WeakMap<WebSocket, Conn>();

  constructor(ctx: DurableObjectState, env: Env) {
    super(ctx, env);
    // Answered without waking this object up, so idle lists cost nothing.
    ctx.setWebSocketAutoResponse(new WebSocketRequestResponsePair("ping", "pong"));
    this.room = new SharedListRoom(new SqlStore(ctx.storage.sql), {
      now: () => Date.now(),
      hash: async (text) => [...new Uint8Array(await crypto.subtle.digest("SHA-256", new TextEncoder().encode(text)))].map((b) => b.toString(16).padStart(2, "0")).join(""),
      connections: () => ctx.getWebSockets().filter((w) => w.readyState === WebSocket.OPEN).map((w) => this.conn(w)),
    });
  }

  async create(): Promise<boolean> {
    if (!this.room.create()) return false;
    await this.ctx.storage.setAlarm(this.room.expires!);
    return true;
  }

  async fetch(): Promise<Response> {
    const [client, server] = Object.values(new WebSocketPair());
    this.ctx.acceptWebSocket(server);
    return new Response(null, { status: 101, webSocket: client });
  }

  async webSocketMessage(ws: WebSocket, message: string | ArrayBuffer): Promise<void> {
    await this.room.onMessage(this.conn(ws), typeof message === "string" ? message : "");
  }

  async webSocketClose(ws: WebSocket): Promise<void> {
    this.room.onClose(this.conn(ws));
    try { ws.close(1000, "closing"); } catch { /* already closed */ }
  }

  async webSocketError(ws: WebSocket): Promise<void> {
    this.room.onClose(this.conn(ws));
  }

  async alarm(): Promise<void> {
    if (this.room.expire()) await this.ctx.storage.deleteAll();
    else await this.ctx.storage.setAlarm(this.room.expires!);
  }

  private conn(ws: WebSocket): Conn {
    let c = this.conns.get(ws);
    if (!c) {
      c = {
        get member() { return (ws.deserializeAttachment() as number | null) ?? null; },
        setMember: (id) => ws.serializeAttachment(id),
        send: (text) => { try { ws.send(text); } catch { /* its close handler cleans up */ } },
        close: (code, reason) => { try { ws.close(code, reason); } catch { /* already closed */ } },
      };
      this.conns.set(ws, c);
    }
    return c;
  }
}

class SqlStore implements Store {
  private ready: boolean;

  constructor(private readonly sql: SqlStorage) {
    // Mistyped codes end up here too, and shouldn't leave anything behind. So the table is only made for real lists.
    this.ready = sql.exec("SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = 'kv'").toArray().length > 0;
  }
  get<T>(key: string): T | null {
    if (!this.ready) return null;
    const row = this.sql.exec<{ v: string }>("SELECT v FROM kv WHERE k = ?", key).toArray()[0];
    return row ? (JSON.parse(row.v) as T) : null;
  }
  put(key: string, value: unknown): void {
    if (!this.ready) this.sql.exec("CREATE TABLE IF NOT EXISTS kv (k TEXT PRIMARY KEY, v TEXT NOT NULL) WITHOUT ROWID");
    this.ready = true;
    this.sql.exec("INSERT INTO kv (k, v) VALUES (?, ?) ON CONFLICT (k) DO UPDATE SET v = excluded.v", key, JSON.stringify(value));
  }
  delete(key: string): void {
    if (this.ready) this.sql.exec("DELETE FROM kv WHERE k = ?", key);
  }
  list<T>(prefix: string): T[] {
    if (!this.ready) return [];
    return this.sql.exec<{ v: string }>("SELECT v FROM kv WHERE substr(k, 1, ?) = ?", prefix.length, prefix).toArray().map((r) => JSON.parse(r.v) as T);
  }
  clear(): void {
    this.sql.exec("DROP TABLE IF EXISTS kv");
    this.ready = false;
  }
}
