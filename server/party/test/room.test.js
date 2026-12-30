import { env, exports } from "cloudflare:workers";
import { runInDurableObject, runDurableObjectAlarm } from "cloudflare:test";
import { expect, it } from "vitest";

const b64 = (buf) => btoa(String.fromCharCode(...new Uint8Array(buf))).replaceAll("+", "-").replaceAll("/", "_").replaceAll("=", "");
const sha = async (t) => b64(await crypto.subtle.digest("SHA-256", new TextEncoder().encode(t)));
const room = async () => {
  const leader = b64(crypto.getRandomValues(new Uint8Array(32)));
  return { leader, code: await sha("duo-room:" + leader) };
};
const call = (method, key, body) => exports.default.fetch("https://x/v1/room", { method, headers: key ? { Authorization: "Bearer " + key } : {}, body });
const state = { character: "แมวส้ม", channel: "35", target: { region: "ที่ราบสูง", name: "ทุ่งหิน", id: null }, map: "ทุ่งหิน", mapId: "m1", farming: true, atCamp: false, boss: false, running: true };

it("ลูกตี้อ่านสถานะล่าสุดของหัวตี้ได้ และแต่ละห้องแยกกัน", async () => {
  const a = await room(), b = await room();
  expect((await call("GET", a.code)).status).toBe(404);
  expect((await call("PUT", a.leader, JSON.stringify({ ...state, secret: "ตัดทิ้ง" }))).status).toBe(200);
  await call("PUT", a.leader, JSON.stringify({ ...state, channel: "36" }));
  const got = await (await call("GET", a.code)).json();
  expect(got.state).toEqual({ ...state, channel: "36" });
  expect(got.ageMs).toBeLessThan(5000);
  expect((await call("GET", b.code)).status).toBe(404);
});

it("รหัสลูกตี้ส่งสถานะแทนหัวตี้ไม่ได้ รหัสหัวตี้ก็ไม่ใช่รหัสอ่าน", async () => {
  const a = await room();
  await call("PUT", a.leader, JSON.stringify(state));
  await call("PUT", a.code, JSON.stringify({ ...state, character: "คนอื่น" })); // ไปลงอีกห้องที่ไม่มีใครอ่าน
  expect((await (await call("GET", a.code)).json()).state.character).toBe("แมวส้ม");
  expect((await call("GET", a.leader)).status).toBe(404);
});

it("ไม่รับรหัสหรือข้อมูลที่ผิดรูป", async () => {
  const a = await room();
  expect((await call("GET")).status).toBe(401);
  expect((await call("GET", "abc")).status).toBe(401);
  expect((await call("PUT", a.leader, "ไม่ใช่ json")).status).toBe(400);
  expect((await call("PUT", a.leader, JSON.stringify({ ...state, character: "" }))).status).toBe(400);
  expect((await call("PUT", a.leader, "x".repeat(3000))).status).toBe(413);
  expect((await call("DELETE", a.leader)).status).toBe(405);
  expect((await exports.default.fetch("https://x/")).status).toBe(404);
});

it("ห้องที่ไม่มีใครส่งเกินหนึ่งวันถูกลบ ห้องที่ยังใช้อยู่ไม่ถูกลบ", async () => {
  const a = await room();
  await call("PUT", a.leader, JSON.stringify(state));
  const stub = env.ROOM.getByName(await sha("room:" + a.code));
  expect(await runDurableObjectAlarm(stub)).toBe(true);
  expect((await call("GET", a.code)).status).toBe(200);
  await runInDurableObject(stub, (_, ctx) => ctx.storage.kv.put("room", { state, at: Date.now() - 25 * 3600e3 }));
  expect(await runDurableObjectAlarm(stub)).toBe(true);
  expect((await call("GET", a.code)).status).toBe(404);
});

it("ยิงถี่เกินไปถูกปฏิเสธ", async () => {
  const a = await room(), got = [];
  for (let i = 0; i < 65; i++) got.push((await call("GET", a.code)).status);
  expect(got.at(-1)).toBe(429);
});
