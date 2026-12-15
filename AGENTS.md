# คำแนะนำสำหรับ AI ที่ทำงานใน repo นี้

Night Camp Farm เป็นแอป Windows (C# .NET 10, WPF) ที่คุมเบราว์เซอร์เกม Night Camp ให้ฟาร์มเอง

- **ภาพรวมและโครงสร้างโค้ด:** [README.md](README.md) (หัวข้อ "สำหรับคนพัฒนา")
- **แต่ละระบบทำงานยังไง:** [SYSTEMS.md](SYSTEMS.md)
- **ออกเวอร์ชันใหม่:** [RELEASING.md](RELEASING.md) อ่านให้จบก่อนเริ่มทำ release

## build และเทส

```powershell
dotnet build src/NightCamp.App
dotnet test NightCampMonitor.slnx
```

## กฎการ release (รายละเอียดใน RELEASING.md)

- ออก release ผ่าน `pwsh installer\release.ps1` เท่านั้น ไม่ทำแต่ละขั้นเอง
- **ห้าม** รัน `release.ps1 -Publish`, push, ติดแท็ก หรือสร้าง GitHub Release จนกว่าเจ้าของโปรเจกต์จะบอกในแชตว่าเวอร์ชันนั้น "ผ่าน"
- push แท็ก `v*` = GitHub Actions ([.github/workflows/release.yml](.github/workflows/release.yml)) ออก Release ให้คนเล่นทุกคนทันที แท็กทดลอง `v<เลข>-test<n>` ก็ต้องได้คำอนุญาตก่อนเหมือนกัน
- หนึ่งเวอร์ชันมีเลขใหม่หนึ่งเลข พร้อม `installer/patchnotes/<เลข>.md` ห้ามทับเวอร์ชันที่มีแท็กแล้ว
- merge เข้า master ตรง ๆ ผ่านสคริปต์ ไม่เปิด Pull Request (เฉพาะเจ้าของ repo: master มีกฎต้องผ่าน CI ซึ่งเจ้าของข้ามได้ · คนอื่นต้องเปิด PR · PR ที่ไม่ใช่ Draft จะ merge เองเมื่อ CI ผ่าน ยังไม่พร้อมให้เปิดเป็น Draft)
- ไม่ลบ branch หลัง merge
