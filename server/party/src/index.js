// ห้องปาร์ตี้ข้ามเครื่อง: หัวตี้ส่งสถานะล่าสุด ลูกตี้มาอ่าน
//
// PUT /v1/room  Authorization: Bearer <รหัสหัวตี้>   → เก็บสถานะล่าสุด (ทับของเดิม ไม่เก็บประวัติ)
// GET /v1/room  Authorization: Bearer <รหัสลูกตี้>   → { state, ageMs } หรือ 404 ถ้ายังไม่มีใครส่ง
//
// รหัสลูกตี้คำนวณจากรหัสหัวตี้ด้วย SHA-256 ทางเดียว: ลูกตี้อ่านได้ แต่ย้อนไปหารหัสหัวตี้เพื่อส่งสถานะแทนไม่ได้
// ชื่อห้องเป็น hash ของรหัสลูกตี้อีกชั้น จึงไม่มีรหัสตัวจริงเก็บอยู่บนเซิร์ฟเวอร์
import { DurableObject } from "cloudflare:workers";

const KEEP_MS = 24 * 60 * 60 * 1000; // ห้องที่ไม่มีใครส่งเกินหนึ่งวัน: ลบทิ้ง
const MAX_BODY = 2048;
const KEY = /^[A-Za-z0-9_-]{43}$/; // 32 ไบต์แบบ base64url

export class PartyRoom extends DurableObject {
  async save(state) {
    this.ctx.storage.kv.put("room", { state, at: Date.now() });
    if ((await this.ctx.storage.getAlarm()) === null) await this.ctx.storage.setAlarm(Date.now() + KEEP_MS);
  }

  read() {
    const room = this.ctx.storage.kv.get("room");
    return room ? { state: room.state, ageMs: Math.max(0, Date.now() - room.at) } : null;
  }

  async alarm() {
    const room = this.ctx.storage.kv.get("room");
    const left = room ? room.at + KEEP_MS - Date.now() : 0;
    if (left > 0) await this.ctx.storage.setAlarm(Date.now() + left);
    else await this.ctx.storage.deleteAll();
  }
}

const sha = async (text) => {
  const hash = new Uint8Array(await crypto.subtle.digest("SHA-256", new TextEncoder().encode(text)));
  return btoa(String.fromCharCode(...hash)).replaceAll("+", "-").replaceAll("/", "_").replaceAll("=", "");
};
const reply = (status, body) => Response.json(body, { status, headers: { "Cache-Control": "no-store" } });

const text = (v, max) => (typeof v === "string" && v.length <= max ? v : null);

/** รับเฉพาะช่องที่รู้จัก · null = ข้อมูลใช้ไม่ได้ */
function clean(s) {
  if (!s || typeof s !== "object") return null;
  const character = text(s.character, 40);
  if (!character) return null;
  const t = s.target && typeof s.target === "object" ? s.target : null;
  const name = t && text(t.name, 80);
  return {
    character,
    channel: text(s.channel, 10),
    target: name ? { region: text(t.region, 80) ?? "", name, id: text(t.id, 80) } : null,
    map: text(s.map, 80),
    mapId: text(s.mapId, 80),
    farming: s.farming === true,
    atCamp: s.atCamp === true,
    boss: s.boss === true,
    running: s.running === true,
  };
}

export default {
  async fetch(request, env) {
    if (new URL(request.url).pathname !== "/v1/room") return reply(404, { error: "not_found" });
    if (request.method !== "GET" && request.method !== "PUT") return reply(405, { error: "method" });
    const key = /^Bearer (\S+)$/.exec(request.headers.get("Authorization") ?? "")?.[1] ?? "";
    if (!KEY.test(key)) return reply(401, { error: "bad_code" });

    const code = request.method === "PUT" ? await sha("duo-room:" + key) : key;
    const id = await sha("room:" + code);
    if (!(await env.LIMIT.limit({ key: request.method + id })).success) return reply(429, { error: "too_many" });
    const room = env.ROOM.getByName(id);

    if (request.method === "GET") {
      const found = await room.read();
      return found ? reply(200, found) : reply(404, { error: "no_state" });
    }
    if (Number(request.headers.get("Content-Length") ?? 0) > MAX_BODY) return reply(413, { error: "too_big" });
    const body = await request.text();
    if (body.length > MAX_BODY) return reply(413, { error: "too_big" });
    let state = null;
    try { state = clean(JSON.parse(body)); } catch { /* ไม่ใช่ JSON */ }
    if (!state) return reply(400, { error: "bad_state" });
    await room.save(state);
    return reply(200, { ok: true });
  },
};
