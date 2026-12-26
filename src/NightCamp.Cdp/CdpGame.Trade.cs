using System.Text.Json;
using NightCamp.Core;

namespace NightCamp.Cdp;

// ฝากเงินส่วนเกินเข้าคลังร่วมไอดี (vault) และเทรดเงินส่วนเกินข้ามจอ (xtrade)
public sealed partial class CdpGame
{
    async Task<CommandResult> DepositVaultCoins(VaultDepositCmd c, CancellationToken ct)
    {
        if (c.Amount <= 0) return CommandResult.Fail("จำนวนเงินที่ฝากต้องมากกว่า 0");
        var camp = c.Camp;
        if (!string.IsNullOrWhiteSpace(camp.Name) && !await IsAtMapNameAsync(camp.Name, ct))
        {
            var tr = await Travel(new TravelCmd(camp, true, null, null), ct, warpOnly: true);
            if (!tr.Ok) return tr with { CampUnreachable = true };
        }

        var goldBefore = await ReadGoldAsync(ct);
        if (goldBefore is not { } before) return CommandResult.Fail("อ่านจำนวนเงินในตัวไม่ได้");
        var deposit = Math.Min(c.Amount, before);
        if (deposit <= 0) return CommandResult.Fail("เงินในตัวไม่พอฝาก");

        var openRes = await EvalAsync<string>("""
            (() => {
              const PO = window.NC && NC.PremiumOnline;
              if (!PO) return 'ไม่พบระบบคลังร่วมไอดี';
              if (PO.has && !PO.has()) return 'ไอดีนี้ยังไม่ได้เปิดใช้คลังร่วม (Premium)';
              if (!PO.openVault) return 'เกมไม่มีคำสั่งเปิดคลังร่วม';
              PO.openVault();
              return 'ok';
            })()
            """, ct);
        if (openRes != "ok") return CommandResult.Fail(openRes ?? "เปิดคลังร่วมไม่สำเร็จ");

        // รอหน้าต่างคลังร่วมโหลดเสร็จ
        bool ready = false;
        for (int i = 0; i < 30; i++)
        {
            await Wait(200, ct);
            ready = await EvalAsync<bool>("""
                (() => {
                  const w = document.querySelector('#sq .win[data-sq=vault]');
                  if (!w) return false;
                  const txt = w.textContent || '';
                  return txt.includes('เหรียญ') && !txt.includes('กำลังเปิด');
                })()
                """, ct);
            if (ready) break;
        }
        if (!ready)
        {
            await CloseVaultWindowAsync(ct);
            return CommandResult.Fail("รอหน้าต่างคลังร่วมโหลดไม่ทัน");
        }

        // กรอกจำนวนเงินฝากแล้วกดปุ่มฝากเหรียญ
        var depRes = await EvalAsync<string>($$"""
            (() => {
              const w = document.querySelector('#sq .win[data-sq=vault]');
              if (!w) return 'ไม่พบหน้าต่างคลังร่วม';
              const amt = {{deposit}};
              const inputs = [...w.querySelectorAll('input')].filter(i => i.type !== 'checkbox' && i.type !== 'radio');
              const coinInput = inputs.find(i => /coin|gold|amt|vc/i.test(i.name + ' ' + i.placeholder + ' ' + [...Object.keys(i.dataset)].join(' ')))
                || inputs.find(i => i.type === 'number')
                || inputs[0];
              if (!coinInput) {
                const btns = [...w.querySelectorAll('button')].map(b => (b.textContent || '').trim()).filter(Boolean).slice(0, 12).join('|');
                return 'ไม่พบช่องกรอกจำนวนเหรียญ (ปุ่มที่เห็น: ' + btns + ')';
              }
              coinInput.focus();
              coinInput.value = String(amt);
              coinInput.dispatchEvent(new Event('input', { bubbles: true }));
              coinInput.dispatchEvent(new Event('change', { bubbles: true }));
              coinInput.dispatchEvent(new FocusEvent('focusout', { bubbles: true }));
              const btns = [...w.querySelectorAll('button')].filter(b => !b.disabled);
              const depBtn = btns.find(b => /ฝาก/.test((b.textContent || '').trim()) && !/ของ|ไอเทม|ทั้ง/.test((b.textContent || '').trim()))
                || btns.find(b => /ฝาก/.test((b.textContent || '').trim()));
              if (!depBtn) {
                const names = btns.map(b => (b.textContent || '').trim()).filter(Boolean).slice(0, 12).join('|');
                return 'ไม่พบปุ่มฝากเหรียญ (ปุ่มที่เห็น: ' + names + ')';
              }
              depBtn.click();
              return 'ok';
            })()
            """, ct);

        if (depRes != "ok")
        {
            await CloseVaultWindowAsync(ct);
            return CommandResult.Fail(depRes ?? "สั่งฝากเหรียญไม่สำเร็จ");
        }

        long after = before;
        for (int i = 0; i < 25; i++)
        {
            await Wait(200, ct);
            if (await ReadGoldAsync(ct) is { } cur && cur < before)
            {
                after = cur;
                break;
            }
        }
        await CloseVaultWindowAsync(ct);

        var moved = before - after;
        if (moved <= 0)
            return CommandResult.Fail("กดฝากแล้วแต่เหรียญในตัวยังไม่ลด");
        return CommandResult.Success($"ฝากเงินเข้าคลังร่วมแล้ว {moved:N0} เหรียญ (เหลือในตัว {after:N0})");
    }

    async Task CloseVaultWindowAsync(CancellationToken ct)
    {
        await EvalAsync<bool>("""
            (() => {
              const sq = window.NC && NC.SQ;
              if (sq && sq.close) { sq.close('vault'); return true; }
              const x = document.querySelector('#sq .win[data-sq=vault] [data-a=close], #sq .win[data-sq=vault] .tb button');
              if (x) { x.click(); return true; }
              return false;
            })()
            """, ct);
    }

    async Task<CommandResult> TradeGold(TradeGoldCmd c, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(c.PartnerName))
            return CommandResult.Fail("ยังไม่ได้ตั้งชื่อคู่เทรด");
        var partner = c.PartnerName.Trim();
        var camp = c.Camp;

        if (!string.IsNullOrWhiteSpace(camp.Name) && !await IsAtMapNameAsync(camp.Name, ct))
        {
            var tr = await Travel(new TravelCmd(camp, true, null, null), ct, warpOnly: true);
            if (!tr.Ok) return tr with { CampUnreachable = true };
        }

        var goldBefore = await ReadGoldAsync(ct);
        if (goldBefore is not { } before) return CommandResult.Fail("อ่านจำนวนเงินในตัวไม่ได้");
        if (c.IsSender && (c.GiveCoins <= 0 || before < c.GiveCoins))
            return CommandResult.Fail($"เงินในตัวไม่พอส่งเทรด (มี {before:N0} ต้องการ {c.GiveCoins:N0})");

        if (c.IsSender)
        {
            // ส่งคำขอแลกของไปหาตัวละครที่ชื่อตรงกันเป๊ะ
            var askRes = await EvalAsync<string>($$"""
                (() => {
                  const partner = {{JsonSerializer.Serialize(partner)}};
                  const remotes = window.NC?.Net?.remotes;
                  if (!remotes || typeof remotes.values !== 'function') return 'ไม่พบรายชื่อผู้เล่นในแมปนี้';
                  let target = null;
                  for (const r of remotes.values()) {
                    if (r && r.named && String(r.name || '').trim().toLowerCase() === partner.toLowerCase()) {
                      target = r; break;
                    }
                  }
                  if (!target) return 'ยังไม่เห็น ' + partner + ' ในแมปนี้';
                  const peer = String(target.peer || target.id || '');
                  if (!peer) return 'ไม่พบรหัสผู้เล่นของ ' + partner;
                  if (window.NC?.OnlineWorld?.send) {
                    window.NC.OnlineWorld.send({ action: 'xtrade', kind: 'ask', to: peer, peer });
                    return 'ok';
                  }
                  return 'เกมไม่มีคำสั่งส่งคำขอเทรด';
                })()
                """, ct);
            if (askRes != "ok")
                return CommandResult.Fail(askRes ?? "ส่งคำขอเทรดไม่สำเร็จ");
        }

        // รอหน้าต่างแลกของ (xtrade) เปิด และตรวจชื่อคู่เทรดให้ตรงเป๊ะ
        bool opened = false;
        bool coinsPut = false;
        var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(60);
        while (DateTimeOffset.UtcNow < deadline)
        {
            await Wait(300, ct);
            var step = await EvalAsync<string>($$"""
                (() => {
                  const partner = {{JsonSerializer.Serialize(partner)}}.toLowerCase();
                  const isSender = {{(c.IsSender ? "true" : "false")}};
                  const giveCoins = {{(c.IsSender ? c.GiveCoins : 0)}};
                  const coinsPut = {{(coinsPut ? "true" : "false")}};
                  const w = document.querySelector('#sq .win[data-sq=xtrade]');
                  if (!w) {
                    // ฝั่งรับ: ลองกดปุ่มรับคำเชิญแลกของที่เด้งมาถ้าชื่อตรงกัน
                    if (!isSender) {
                      const invite = [...document.querySelectorAll('#sq .win, .toast, [role=dialog]')]
                        .find(el => /แลก/.test(el.textContent || '') && (el.textContent || '').toLowerCase().includes(partner));
                      if (invite) {
                        const acc = [...invite.querySelectorAll('button')].find(b => !b.disabled && /รับ|ตกลง|เปิด/.test((b.textContent || '').trim()));
                        if (acc) { acc.click(); return 'accepted'; }
                      }
                    }
                    return 'waiting';
                  }
                  const txt = (w.textContent || '').toLowerCase();
                  if (!txt.includes(partner)) return 'mismatch';
                  if (isSender && !coinsPut) {
                    const box = w.querySelector('input[data-tc]');
                    if (!box) return 'open-no-box';
                    box.focus();
                    box.value = String(giveCoins);
                    box.dispatchEvent(new Event('input', { bubbles: true }));
                    box.dispatchEvent(new Event('change', { bubbles: true }));
                    box.dispatchEvent(new FocusEvent('focusout', { bubbles: true }));
                    return 'coins-put';
                  }
                  const btns = [...w.querySelectorAll('button')].filter(b => !b.disabled);
                  const okBtn = btns.find(b => /ยืนยัน|ตกลง|แลก/.test((b.textContent || '').trim()))
                    || btns.find(b => /ล็อก|พร้อม/.test((b.textContent || '').trim()));
                  if (okBtn) { okBtn.click(); return 'clicked:' + (okBtn.textContent || '').trim(); }
                  return 'open';
                })()
                """, ct);

            if (step == "mismatch")
            {
                await CancelXTradeAsync(ct);
                return CommandResult.Fail($"ชื่อคู่เทรดไม่ตรงกับ {partner} · ยกเลิกทันทีเพื่อความปลอดภัย");
            }
            if (step == "coins-put")
            {
                opened = true;
                coinsPut = true;
                await Wait(350, ct);
                continue;
            }
            if (step is not null && (step.StartsWith("open") || step.StartsWith("clicked") || step == "accepted"))
                opened = true;
            if (opened && step == "waiting")
                break; // หน้าต่างปิดแล้ว = ลองตรวจยอดเงิน

            if (await ReadGoldAsync(ct) is { } cur)
            {
                if (c.IsSender && cur <= before - c.GiveCoins)
                    return CommandResult.Success($"เทรดส่งเงินให้ {partner} สำเร็จ {before - cur:N0} เหรียญ (เหลือ {cur:N0})");
                if (!c.IsSender && cur > before)
                    return CommandResult.Success($"รับเทรดเงินจาก {partner} สำเร็จ +{cur - before:N0} เหรียญ (รวม {cur:N0})");
            }
        }

        if (await ReadGoldAsync(ct) is { } after)
        {
            if (c.IsSender && after < before)
                return CommandResult.Success($"เทรดส่งเงินให้ {partner} สำเร็จ {before - after:N0} เหรียญ (เหลือ {after:N0})");
            if (!c.IsSender && after > before)
                return CommandResult.Success($"รับเทรดเงินจาก {partner} สำเร็จ +{after - before:N0} เหรียญ (รวม {after:N0})");
        }

        await CancelXTradeAsync(ct);
        return CommandResult.Fail(opened ? "เทรดไม่จบภายใน 60 วินาที · ยกเลิกแล้ว" : $"ยังไม่เห็นหน้าต่างเทรดกับ {partner} ภายใน 60 วินาที");
    }

    async Task CancelXTradeAsync(CancellationToken ct)
    {
        await EvalAsync<bool>("""
            (() => {
              const sq = window.NC && NC.SQ;
              if (sq && sq.close) { sq.close('xtrade'); return true; }
              const x = document.querySelector('#sq .win[data-sq=xtrade] [data-a=close], #sq .win[data-sq=xtrade] .tb button');
              if (x) { x.click(); return true; }
              return false;
            })()
            """, ct);
    }

    async Task<bool> IsAtMapNameAsync(string expectedName, CancellationToken ct)
    {
        var cur = await EvalAsync<string>("window.NC?.MAPS?.[window.__nc?.game?.mapId]?.name || ''", ct);
        return !string.IsNullOrWhiteSpace(cur) && string.Equals(cur.Trim(), expectedName.Trim(), StringComparison.Ordinal);
    }

    async Task<long?> ReadGoldAsync(CancellationToken ct)
    {
        var g = await EvalAsync<double?>("window.__nc?.game?.player?.coins ?? null", ct);
        return g is { } v && double.IsFinite(v) ? (long)Math.Round(v) : null;
    }
}
