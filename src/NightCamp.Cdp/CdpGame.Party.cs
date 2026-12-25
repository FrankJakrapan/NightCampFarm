using System.Text.Json;
using NightCamp.Core;

namespace NightCamp.Cdp;

// ปาร์ตี้: อ่านสถานะ กติกา สมาชิก เพื่อน/คนใกล้ตัว และสั่งปรับกติกาหรือจัดการปาร์ตี้จากในแอปได้เหมือนกด P ในเกม
public sealed partial class CdpGame
{
    static readonly JsonSerializerOptions PartyJsonOpt = new() { PropertyNameCaseInsensitive = true };

    public async Task<PartySnapshot?> ReadPartyAsync(CancellationToken ct)
    {
        var json = await EvalAsync<string>("""
            (() => {
              const PN = window.NC && NC.PartyNet, PW = window.NC && NC.PartyWin, O = window.NC && NC.Online;
              const g = window.__nc && window.__nc.game;
              if (!PN || !g || !g.player) return '';
              const mapName = id => !id ? '' : ((window.NC?.MAPS?.[id] || {}).name || id);
              const jobName = id => { const j = window.NC?.JOBS?.[id]; return (j && (j.th || j.name)) || id || ''; };
              const online = !!(O && O.status === 'online' && window.NC?.Net?.room);
              const inParty = !!PN.inParty();
              const isLeader = !!PN.isLeader();
              const R = PN.roster ? PN.roster() : null;
              const mePeer = (PN.me && PN.me()) || '';
              const rawPeople = (PW && PW.people ? PW.people() : PN.people ? PN.people() : []) || [];
              const members = rawPeople.map(m => {
                const peer = String(m.peer || '');
                const hp = typeof m.hp === 'number' && Number.isFinite(m.hp) ? Math.max(0, Math.min(100, Math.round(m.hp * 100))) : 100;
                const jid = String(m.job || '');
                const mid = String(m.map || '');
                return {
                  Peer: peer,
                  Name: String(m.name || ''),
                  Level: Math.round(m.lv || 0),
                  Job: jid,
                  JobName: jobName(jid),
                  MapId: mid,
                  MapName: mapName(mid),
                  HpPct: hp,
                  IsLeader: !!(R && R.lead && peer === R.lead),
                  IsMe: !!(m.me || (mePeer && peer === mePeer)),
                  Online: !m.off,
                  Dead: !!m.dd
                };
              });
              let evenWhy = '';
              try {
                if (PN.evenWhy && rawPeople.length >= 2)
                  evenWhy = String(PN.evenWhy(rawPeople.map(m => ({ name: m.name, lv: m.lv }))) || '');
              } catch (e) {}

              const byId = new Map();
              const remotes = window.NC?.Net?.remotes;
              const memPeers = new Set(members.map(m => m.Peer));
              const memNames = new Set(members.map(m => m.Name.toLowerCase()));
              if (remotes && typeof remotes.values === 'function') {
                for (const r of remotes.values()) {
                  if (!r || !r.named) continue;
                  const id = String(r.peer || r.id || '');
                  if (!id || id === mePeer || memPeers.has(id)) continue;
                  const act = PN.actionFor ? PN.actionFor(r) : { kind: 'invite', label: 'ชวนเข้าตี้', code: 'ok', disabled: false };
                  const why = act.code && act.code !== 'ok' && PN.actionError ? PN.actionError(act.code) : (act.tip || '');
                  byId.set(id, {
                    Id: id,
                    Name: String(r.name || ''),
                    Level: Math.round(r.lv || 0),
                    JobName: jobName(String(r.job || '')),
                    MapName: mapName(String(r.map || g.mapId || '')),
                    Channel: (NC.OnlineChannels && NC.OnlineChannels.current ? NC.OnlineChannels.current() : '') || '',
                    Online: true,
                    IsFriend: false,
                    InSameMap: !r.map || r.map === g.mapId,
                    ActionKind: String(act.kind || 'invite'),
                    ActionLabel: String(act.label || 'ชวนเข้าตี้'),
                    CanInvite: !!(online && (!act.disabled && act.code === 'ok')),
                    DisabledReason: why ? String(why) : null
                  });
                }
              }

              const friends = (window.NC?.OnlineStore?.social?.friends || []);
              for (const f of friends) {
                if (!f) continue;
                const id = String(f.id || '');
                const nm = String(f.name || '');
                if (!nm || memNames.has(nm.toLowerCase()) || (id && memPeers.has(id))) continue;
                const existing = id ? byId.get(id) : [...byId.values()].find(x => x.Name.toLowerCase() === nm.toLowerCase());
                if (existing) {
                  existing.IsFriend = true;
                  if (!existing.Channel && f.channelId) existing.Channel = String(f.channelId);
                  continue;
                }
                const fOnline = !!f.online;
                const canBoardInv = !!(online && fOnline && id && (!inParty || isLeader) && members.length < 5);
                const reason = !online ? 'เกมออฟไลน์'
                  : !fOnline ? 'ออฟไลน์'
                  : inParty && !isLeader ? 'หัวตี้เท่านั้นที่ชวนได้'
                  : members.length >= 5 ? 'ปาร์ตี้เต็มแล้ว'
                  : '';
                byId.set(id || ('f:' + nm), {
                  Id: id,
                  Name: nm,
                  Level: Math.round(f.lv || 0),
                  JobName: jobName(String(f.job || '')),
                  MapName: mapName(String(f.mapId || '')),
                  Channel: String(f.channelId || ''),
                  Online: fOnline,
                  IsFriend: true,
                  InSameMap: !!(f.mapId && f.mapId === g.mapId),
                  ActionKind: 'boardInvite',
                  ActionLabel: 'ชวนเข้าตี้',
                  CanInvite: canBoardInv,
                  DisabledReason: reason || null
                });
              }

              const candidates = [...byId.values()].sort((a, b) =>
                (b.Online ? 1 : 0) - (a.Online ? 1 : 0)
                || (b.InSameMap ? 1 : 0) - (a.InSameMap ? 1 : 0)
                || (b.IsFriend ? 1 : 0) - (a.IsFriend ? 1 : 0)
                || a.Name.localeCompare(b.Name, 'th'));

              const inc = PN.incoming ? PN.incoming() : null;
              const incoming = inc ? {
                Kind: String(inc.kind || 'invite'),
                FromName: String(inc.fromName || inc.name || ''),
                PartyId: inc.pid ? String(inc.pid) : null,
                Summary: inc.kind === 'request'
                  ? `${inc.fromName || inc.name || 'มีคน'} ขอเข้าร่วมปาร์ตี้`
                  : `${inc.fromName || inc.name || 'หัวตี้'} ชวนเข้าปาร์ตี้`
              } : null;

              const logs = (Array.isArray(PN.log) ? PN.log : []).slice(-10).reverse().map(x => String((x && x.text) || x || ''));
              return JSON.stringify({
                Online: online,
                InParty: inParty,
                PartyId: R && R.pid ? String(R.pid) : null,
                IsLeader: isLeader,
                SelfPeer: String(mePeer),
                SelfName: String(g.player.name || ''),
                SelfLevel: Math.round(g.player.lv || 0),
                Loot: String((R && R.loot) || 'f'),
                Exp: (R && R.exp === 'e') ? 'e' : 'o',
                Group: (R && R.grp === 'g') ? 'g' : 's',
                WaitSeconds: Math.round((R && R.wait) || 180),
                EvenWhy: evenWhy || null,
                Members: members,
                Candidates: candidates,
                Incoming: incoming,
                RecentLogs: logs
              });
            })()
            """, ct);
        if (string.IsNullOrEmpty(json)) return null;
        return JsonSerializer.Deserialize<PartySnapshot>(json, PartyJsonOpt);
    }

    public async Task<CommandResult> SetPartyRulesAsync(string? loot, string? exp, string? group, int? waitSeconds, CancellationToken ct)
    {
        var r = await EvalAsync<string>($$"""
            (() => {
              const PN = window.NC && NC.PartyNet;
              if (!PN) return 'เกมไม่มีระบบปาร์ตี้';
              if (!PN.inParty()) return 'ยังไม่ได้อยู่ในปาร์ตี้ (ชวนคนเข้าตี้เพื่อสร้างปาร์ตี้ก่อน)';
              if (!PN.isLeader()) return 'หัวตี้เท่านั้นที่แก้กติกาปาร์ตี้ได้';
              const cur = PN.roster ? PN.roster() : {};
              const nextLoot = {{JsonSerializer.Serialize(loot)}} || cur.loot || 'f';
              const nextExp = {{JsonSerializer.Serialize(exp)}} || cur.exp || 'o';
              if (nextExp === 'e' && cur.exp !== 'e' && PN.evenWhy && PN.people) {
                const why = PN.evenWhy(PN.people());
                if (why) return why;
              }
              PN.setRule(nextLoot, nextExp);
              const nextGrp = {{JsonSerializer.Serialize(group)}};
              if (nextGrp && PN.setGroup) PN.setGroup(nextGrp);
              const nextWait = {{(waitSeconds is { } w ? w : 0)}};
              if (nextWait > 0 && PN.setWait) PN.setWait(nextWait);
              return 'ok';
            })()
            """, ct);
        return r == "ok" ? CommandResult.Success("อัปเดตกติกาปาร์ตี้แล้ว") : CommandResult.Fail(r ?? "ปรับกติกาไม่สำเร็จ");
    }

    public async Task<CommandResult> PartyActionAsync(string kind, string? targetId, string? targetName, CancellationToken ct)
    {
        if (kind == "warp")
            return await WarpToFriend(new WarpToFriendCmd(targetName ?? "", null, null), ct);

        if (kind == "goto")
        {
            var gr = await EvalAsync<string>($$"""
                (() => {
                  const S = window.NC && NC.Social, g = window.__nc && window.__nc.game;
                  const nm = {{JsonSerializer.Serialize(targetName ?? "")}};
                  if (!S || !S.goTo || !g) return 'เกมไม่รองรับคำสั่งเดินไปหาเพื่อน';
                  const why = S.goWhy ? S.goWhy(nm) : '';
                  if (why) return why;
                  return S.goTo(g, nm) ? 'ok' : 'สั่งเดินไปหาไม่ได้';
                })()
                """, ct);
            return gr == "ok" ? CommandResult.Success($"กำลังเดิน/ย้ายไปหา {targetName}") : CommandResult.Fail(gr ?? "เดินไปหาไม่สำเร็จ");
        }

        var res = await EvalAsync<string>($$"""
            (() => {
              const PN = window.NC && NC.PartyNet, PB = window.NC && NC.PartyBoard;
              if (!PN) return 'เกมไม่มีระบบปาร์ตี้';
              const kind = {{JsonSerializer.Serialize(kind)}};
              const tid = {{JsonSerializer.Serialize(targetId ?? "")}};
              const tname = {{JsonSerializer.Serialize(targetName ?? "")}};
              if (kind === 'invite') {
                if (!tid) return 'ไม่พบรหัสผู้เล่น';
                const r = window.NC?.Net?.remotes?.get(tid);
                if (r) {
                  const c = PN.invite(tid);
                  return c === 'ok' ? 'ok' : (PN.actionError ? PN.actionError(c) : 'ชวนไม่ได้');
                }
                if (PB && PB.invite) { PB.invite(tid); return 'ok'; }
                return 'ชวนผู้เล่นข้ามแมปไม่ได้ตอนนี้';
              }
              if (kind === 'request') {
                const c = PN.request(tid);
                return c === 'ok' ? 'ok' : (PN.actionError ? PN.actionError(c) : 'ส่งคำขอไม่ได้');
              }
              if (kind === 'kick') { if (!PN.isLeader()) return 'หัวตี้เท่านั้น'; PN.kick(tid); return 'ok'; }
              if (kind === 'lead') { if (!PN.isLeader()) return 'หัวตี้เท่านั้น'; PN.lead(tid); return 'ok'; }
              if (kind === 'leave') { if (!PN.inParty()) return 'ยังไม่ได้อยู่ในปาร์ตี้'; PN.leave(); return 'ok'; }
              if (kind === 'accept' || kind === 'reject') { PN.answer(kind === 'accept'); return 'ok'; }
              return 'ไม่รู้จักคำสั่งปาร์ตี้';
            })()
            """, ct);
        return res == "ok" ? CommandResult.Success($"ส่งคำสั่งปาร์ตี้ ({targetName ?? kind}) แล้ว") : CommandResult.Fail(res ?? "ทำรายการไม่สำเร็จ");
    }
}
