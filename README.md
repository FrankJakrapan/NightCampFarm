# Night Camp Farm

แอป Windows ที่คุมเบราว์เซอร์เกม Night Camp ให้ฟาร์มเอง ใช้ AUTO ฟรีของเกม ไม่ใช้ Premium

- คู่มือสำหรับคนใช้: [installer/วิธีใช้.md](installer/วิธีใช้.md)
- แต่ละระบบทำงานยังไง: [SYSTEMS.md](SYSTEMS.md)
- ของใหม่แต่ละเวอร์ชัน: [installer/patchnotes](installer/patchnotes)

## เปิดครั้งแรก
1. แท็บ **ตั้งค่า** › **เริ่มต้น**: เลือกเซิร์ฟเวอร์ ช่องตัวละคร แมปหลัก และธาตุอาวุธที่จะเก็บ แล้วกด **บันทึกการตั้งค่า**
2. กด **▶ เริ่มฟาร์ม** แอปเปิดเบราว์เซอร์แยกโปรไฟล์ของตัวเองไปที่ play.nightcamp.app
3. ล็อกอินเองหนึ่งครั้งในหน้าต่างนั้น และให้เบราว์เซอร์จำรหัสไว้ ครั้งต่อไปแอปกดเข้าเกมให้ (แอปไม่เก็บและไม่พิมพ์รหัส)

อยากดูก่อนว่าแอปจะทำอะไร: ตั้งค่า › เบราว์เซอร์และระบบ › การทำงานของแอป › **โหมดดูอย่างเดียว**

## หน้าจอ
| แท็บ | มีอะไร |
|---|---|
| แดชบอร์ด | สถานะตอนนี้ แมป แผนยา ร้านรอบล่าสุด ผลฟาร์มต่อชั่วโมง |
| ตั้งค่า | เริ่มต้น · แมป · ยา · กลับแคมป์และขายของ · การต่อสู้ · เมื่อมีปัญหา · เบราว์เซอร์และระบบ |
| กระเป๋าและคลัง | ของทุกชิ้นพร้อมคะแนน ออป ราคาลุงโกโก้ ราคาตลาดกลาง และลิสต์ที่จะขาย |
| ล่าบอส | ตารางบอส เลือกตัวและลำดับที่จะไปตี |
| Season | Auto Season และฝึกอาชีพเสริม |
| ทดสอบแมป EXP | พาไปฟาร์มจริงทีละแมป แล้วจัดอันดับ EXP ต่อชั่วโมง |
| ทดสอบแมปเงิน | พาไปฟาร์มจริงทีละแมป แล้วจัดอันดับเงินสุทธิต่อชั่วโมง (เหรียญ + ของดรอป − ค่ายา) |
| DPS | ดาเมจที่ทำได้จริง: DPS คริแรงสุด แยกตามธาตุและสกิล |
| สรุป | ผลของรอบล่าสุด และตายเพราะตัวอะไร · อัปเดตเองทุก 1 นาที |
| บันทึกเหตุการณ์ | log ล่าสุด เปิดโฟลเดอร์ log และตั้งการเก็บไฟล์ |

พัก / หยุดอยู่มุมขวาบน · หยุดฉุกเฉิน **Ctrl+Alt+S** (หยุดทุกชุดที่เปิดอยู่) · บันทึกการตั้งค่า **Ctrl+S**

เปิดแล้วฟาร์มเลย: `NightCamp.App.exe --start` (เพิ่ม `--new-night` = ล้างสถานะคืนก่อน)

## ข้อมูลของแอป
อยู่ในโฟลเดอร์ `data` ข้างตัวโปรแกรม **ห้ามส่งให้คนอื่น** เพราะมีการล็อกอินเกมอยู่ในโปรไฟล์เบราว์เซอร์

| ไฟล์ | เก็บอะไร |
|---|---|
| `settings.json` | การตั้งค่าทั้งหมด |
| `state.json` | สถานะการฟาร์ม และข้อมูลแมปที่อ่านจากเกมล่าสุด (ของตัวละครที่เล่นอยู่) |
| `bag.json` | ของในกระเป๋าและคลังที่อ่านล่าสุด พร้อมราคาตลาด |
| `sell-list.json` | ลิสต์ของที่เลือกไว้ขาย |
| `chars\` | ข้อมูลของตัวละครอื่นที่เคยเล่น แยกโฟลเดอร์ละตัว แอปสลับให้เองตอนเปลี่ยนตัว |
| `logs\` | บันทึกเหตุการณ์ |

## รันบน macOS
ต้องติดตั้ง **Google Chrome** หรือ **Microsoft Edge** ไว้ในเครื่อง:

- **แบบโหลดไฟล์สำเร็จรูปจากหน้า Releases:**
  - เครื่องชิป Apple Silicon (M1 / M2 / M3 / M4): โหลด `NightCampFarm-macOS-arm64-v<เวอร์ชัน>.zip`
  - เครื่องชิป Intel: โหลด `NightCampFarm-macOS-x64-v<เวอร์ชัน>.zip`
  - แตกไฟล์แล้วลาก `NightCampFarm.app` ไปไว้ใน `/Applications` (หรือโฟลเดอร์ที่ต้องการ)
  - เปิดครั้งแรกถ้า macOS เตือน Gatekeeper ให้รันคำสั่งนี้ใน Terminal ครั้งเดียว:
    ```bash
    xattr -cr /Applications/NightCampFarm.app
    ```
  - ข้อมูลการตั้งค่าและล็อกอิน (`data`) จะถูกเก็บแยกไว้ที่ `~/Library/Application Support/NightCampFarm/data` อัตโนมัติ (ถ้าก๊อปแอปเป็นชื่ออื่น เช่น `NightCampFarm 2.app` จะได้โฟลเดอร์ข้อมูลแยกอีกไอดีให้เอง) · บันทึกการตั้งค่าใช้ `⌘ Cmd + S` หรือ `Ctrl + S` ได้ทั้งคู่ · ระหว่างฟาร์มแอปเรียก `caffeinate` กันเครื่องหลับให้เอง

- **แบบรันจากโค้ด (ต้องมี .NET 10 SDK):**
  ```bash
  dotnet run --project src/NightCamp.Desktop
  bash installer/pack-macos.sh osx-arm64   # สร้าง NightCampFarm.app.zip ในเครื่อง
  ```

## รันบน Linux
ต้องมี .NET 10 SDK และเบราว์เซอร์ Chrome/Chromium (หรือ Microsoft Edge) ติดตั้งอยู่ เช่น `chromium-browser`, `chromium`, `google-chrome` · แอปจะหาเบราว์เซอร์ใน `PATH` หรือตำแหน่งติดตั้งปกติให้เอง

```bash
dotnet run --project src/NightCamp.Desktop           # เปิดหน้าจอหลัก
dotnet run --project src/NightCamp.Desktop -- --play  # เปิดหน้าต่างเกมของแอปอย่างเดียว
dotnet run --project src/NightCamp.Desktop -- --start # เริ่มฟาร์มทันทีหลังตั้งค่าแล้ว
```

หน้าจอหลักใช้ Avalonia จึงใช้ได้ทั้ง macOS, Linux และ Windows และใช้โครงสร้างโฟลเดอร์ `data` ชุดเดียวกัน · คีย์ลัดหยุดฉุกเฉิน `Ctrl+Alt+S` ใช้ได้เฉพาะ Windows บน macOS/Linux ใช้ปุ่ม **■ หยุด**

## สำหรับคนพัฒนา
ต้องมี .NET 10 SDK

| โฟลเดอร์ | หน้าที่ |
|---|---|
| `src/NightCamp.Core` | ตัวตัดสินใจ (Engine) การตั้งค่า และกฎต่าง ๆ ไม่แตะเบราว์เซอร์ |
| `src/NightCamp.Cdp` | อ่านและกดเกมผ่าน Chrome DevTools (รองรับ Chrome/Chromium/Edge บน Windows, macOS, Linux) |
| `src/NightCamp.App` | หน้าจอ WPF สำหรับ Windows |
| `src/NightCamp.Desktop` | หน้าจอ Avalonia ใช้ได้ทั้ง macOS, Linux และ Windows |
| `tests/NightCamp.Tests` | เทส รวมการจำลองเกมทั้งคืน (`FakeWorld`) |

```powershell
dotnet build src/NightCamp.App        # Windows
dotnet build src/NightCamp.Desktop    # macOS / Linux / Windows
dotnet test tests/NightCamp.Tests     # บน macOS / Linux ใช้เทสนี้ (ทั้ง solution มีโปรเจกต์ WPF)
```

ออกเวอร์ชัน: [RELEASING.md](RELEASING.md)
