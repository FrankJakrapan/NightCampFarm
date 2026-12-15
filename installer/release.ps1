# ออกเวอร์ชันใหม่ของ Night Camp Farm: ทำโฟลเดอร์ใหม่ (ตัวติดตั้ง + zip ส่งเพื่อน + PatchNote.md) ใน D:\NightCampFarm-ตัวแจก
# ขั้นตอน (เจ้าของ 2026-12-12: "ลองเทสในเครื่องก่อน แล้วค่อย push · พอเทสแล้วฉันจะเป็นคนบอกเองว่า version นี้ผ่าน")
#   1) เพิ่มเลข <Version> ใน Directory.Build.props (ฟีเจอร์ใหม่: 1.1.0 · แก้บั๊ก: 1.0.1)
#   2) เขียน installer\patchnotes\<เลข>.md  บรรทัดแรก = เรื่องของเวอร์ชันนี้สั้น ๆ (ใช้ตั้งชื่อโฟลเดอร์) บรรทัดต่อไป = รายละเอียด
#   3) pwsh installer\release.ps1            = ตัวทดสอบ: commit บน branch งาน (อยู่ master = แตก release/v<เลข> ให้) → rebase บน master ล่าสุด
#                                              จาก GitHub → build ตัวติดตั้ง + โฟลเดอร์ในเครื่อง · ยังไม่ขึ้น GitHub · ลงเครื่องทดสอบได้เลย
#                                              (แก้แล้ว build ใหม่ด้วยเลขเดิมได้ ตราบที่ยังไม่ -Publish: commit ของเวอร์ชันนี้ถูกแก้ทับ โฟลเดอร์ทำใหม่)
#   4) เจ้าของบอกว่าผ่าน → pwsh installer\release.ps1 -Publish
#                                            = push branch → merge เข้า master ในเครื่องตรง ๆ (ไม่เปิด PR · เจ้าของขอ 13 ธ.ค. 2026) → push master
#                                              → ติดแท็ก v<เลข> ที่ master แล้ว push แท็ก
#                                              → GitHub Actions (.github/workflows/release.yml) build ตัวติดตั้งจากแท็กนั้นแล้วทำหน้า Release เอง
#                                              (GitHub มีงานใหม่บน master หลังทดสอบ / มีโค้ดที่ยังไม่ commit = ไม่ push ต้อง build ทดสอบใหม่)
#   เริ่มงานใหม่ทุกครั้ง: git switch master → git pull → git switch -c <ชนิด>/<เรื่อง> (อยู่ master ตอนรันสคริปต์ = ดึง master แล้วแตก release/v<เลข> ให้)
#   -SkipTests = ไม่รันเทส · -NoGit = ไม่แตะ git เลย (GitHub Actions ใช้ตัวนี้ build ตัวติดตั้ง)
param([string]$Out = 'D:\NightCampFarm-ตัวแจก', [switch]$SkipTests, [switch]$NoGit, [switch]$Publish)
$ErrorActionPreference = 'Stop'
# (ข้อความจาก git เป็น UTF-8: ไม่ตั้ง = ภาษาไทยเพี้ยน เทียบชื่อ commit ไม่ตรง แล้วได้ commit ซ้ำ)
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false); $OutputEncoding = [Text.UTF8Encoding]::new($false)
$root = Split-Path $PSScriptRoot -Parent
$payload = [IO.Path]::GetFullPath((Join-Path $root '..\release\NightCampFarm'))
$main = 'master'

[xml]$props = Get-Content (Join-Path $root 'Directory.Build.props') -Encoding UTF8
$ver = @($props.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ })[0]
if (-not $ver) { throw 'ไม่เจอ <Version> ใน Directory.Build.props' }
$noteFile = Join-Path $PSScriptRoot "patchnotes\$ver.md"
if (-not (Test-Path $noteFile)) { throw "ยังไม่มี patch note: $noteFile" }
$note = @(Get-Content $noteFile -Encoding UTF8)
$topic = ($note[0].Trim() -replace '[\\/:*?"<>|]', ' ').Trim()
if (-not $topic) { throw 'บรรทัดแรกของ patch note ต้องเป็นเรื่องของเวอร์ชันนี้' }
$name = "v$ver - $topic"
$dest = Join-Path $Out $name
$git = -not $NoGit -and (Test-Path (Join-Path $root '.git'))
# ขึ้น GitHub แล้ว = ห้ามทับ (เวอร์ชันเก่าทั้งหมดอยู่บน GitHub Releases)
if ($git) {
  git -C $root rev-parse -q --verify "refs/tags/v$ver" | Out-Null
  if (-not $LASTEXITCODE) { throw "มีแท็ก v$ver ใน git แล้ว (ขึ้น GitHub ไปแล้ว) · เพิ่มเลขเวอร์ชันก่อน (ไม่ทับของเก่า)" }
}

# ---------- -Publish: เจ้าของทดสอบแล้วบอกว่าผ่าน → push branch, merge เข้า master ตรง (ไม่มี PR), push แท็ก (หน้า Release = GitHub Actions ทำ) ----------
if ($Publish) {
  if (-not $git) { throw '-Publish ต้องใช้ git' }
  $exe = Join-Path $dest "NightCampFarm-Setup-v$ver.exe"
  if (-not (Test-Path -LiteralPath $exe)) { throw "ยังไม่มีตัวทดสอบของ v$ver ($exe) · รัน release.ps1 (ไม่ใส่ -Publish) ก่อน" }
  Push-Location $root
  try {
    $branch = (git branch --show-current).Trim()
    if (-not $branch -or $branch -eq $main) { throw "ต้องอยู่บน branch งานของ v$ver (ตอนนี้: $branch)" }
    if ((git log -1 --format=%s).Trim() -ne $name) { throw "commit ล่าสุดบน $branch ไม่ใช่ `"$name`" · build ทดสอบใหม่ก่อน" }
    if (git status --porcelain) { throw 'มีโค้ดที่ยังไม่ commit (ไม่อยู่ในตัวที่ทดสอบ) · build ทดสอบใหม่ก่อน' }
    # rebase จาก master ก่อน push: ตัวทดสอบ rebase ไว้แล้ว · master มีงานใหม่หลังทดสอบ = โค้ดที่จะขึ้นไม่ใช่ตัวที่ทดสอบ → หยุด
    git fetch -q origin $main; if ($LASTEXITCODE) { throw 'ดึง master จาก GitHub ไม่ผ่าน' }
    git merge-base --is-ancestor "origin/$main" HEAD
    if ($LASTEXITCODE) { throw "GitHub มีงานใหม่บน $main หลังทดสอบ · รัน release.ps1 ใหม่ (rebase รวมงานนั้น) แล้วทดสอบอีกรอบ" }
    git push -q --force-with-lease -u origin $branch; if ($LASTEXITCODE) { throw "push branch $branch ไม่ผ่าน" }
    # merge เข้า master ในเครื่องแล้ว push เลย ไม่เปิด PR (เจ้าของขอ 13 ธ.ค. 2026) · ทีม push ขึ้น master ตรงได้เหมือนกัน
    git switch -q $main; if ($LASTEXITCODE) { throw "สลับไป $main ไม่ผ่าน" }
    git merge -q --ff-only "origin/$main"; if ($LASTEXITCODE) { throw "$main ในเครื่องมี commit ที่ไม่อยู่บน GitHub · ดูก่อน" }
    git merge -q --no-ff $branch -m "Merge branch '$branch': $name"; if ($LASTEXITCODE) { git merge --abort; throw "merge $branch เข้า $main ไม่ผ่าน" }
    git diff --quiet $branch HEAD; if ($LASTEXITCODE) { throw "$main หลัง merge ไม่ตรงกับตัวที่ทดสอบ · ยังไม่ push" }
    git push -q origin $main; if ($LASTEXITCODE) { throw "push $main ไม่ผ่าน (GitHub อาจมีงานใหม่ของทีม: รัน release.ps1 ใหม่แล้วทดสอบอีกรอบ)" }
    # branch งานเก็บไว้ทั้งในเครื่องและบน GitHub (เจ้าของขอ 13 ธ.ค. 2026: ไม่ลบ branch หลัง merge)
    git tag -a "v$ver" -m $name; if ($LASTEXITCODE) { throw "ติดแท็ก v$ver ไม่ผ่าน" }
    # push แท็ก = สั่ง GitHub Actions (release.yml) เทส + build ตัวติดตั้งจากแท็กนี้ แล้วทำหน้า Release ($name) ให้เอง
    git push -q origin "v$ver"; if ($LASTEXITCODE) { throw 'push แท็กไม่ผ่าน' }
    $repo = (git remote get-url origin) -replace '\.git$', ''
    "ขึ้น GitHub แล้ว: merge $branch เข้า $main (ไม่มี PR) · แท็ก v$ver"
    "  หน้า Release: GitHub Actions กำลังทำให้ (~5 นาที) ดูได้ที่ $repo/actions"
  } finally { Pop-Location }
  return
}

# ---------- ตัวทดสอบ: commit + rebase บน branch งาน แล้ว build (ยังไม่ขึ้น GitHub) ----------
New-Item -ItemType Directory -Force $Out | Out-Null
$old = @(Get-ChildItem -LiteralPath $Out -Directory | Where-Object { $_.Name -like "v$ver *" -or $_.Name -eq "v$ver" })
if ($old -and -not $git) { throw "มีเวอร์ชัน $ver แล้ว ($($old[0].Name)) · เพิ่มเลขเวอร์ชันก่อน (ไม่ทับของเก่า)" }
# (มีแท็กเช็กแล้วด้านบน: โฟลเดอร์เลขนี้ที่ยังไม่มีแท็ก = ตัวทดสอบรอบก่อนที่ยังไม่ผ่าน ทำใหม่ทับได้)

if ($git) {
  Push-Location $root
  try {
    $branch = (git branch --show-current).Trim()
    if (-not $branch) { throw 'git ไม่ได้อยู่บน branch (detached HEAD)' }
    if ($branch -eq $main) {
      git pull -q --ff-only origin $main; if ($LASTEXITCODE) { throw "ดึง $main ล่าสุดไม่ผ่าน" }
      $branch = "release/v$ver"; git switch -q -c $branch; if ($LASTEXITCODE) { throw "แตก branch $branch ไม่ผ่าน" }
    }
    git add -A; if ($LASTEXITCODE) { throw 'git add ไม่ผ่าน' }
    git diff --cached --quiet
    if ($LASTEXITCODE) {
      # build ทดสอบรอบก่อนของเลขนี้ไม่ผ่าน แก้แล้ว = แก้ทับ commit เดิม (1 เวอร์ชัน = 1 commit · เปลี่ยนเรื่องใน patch note ก็ยังทับ commit เดิม)
      if ((git log -1 --format=%s).Trim().StartsWith("v$ver - ") -and -not (git branch -r --contains HEAD)) { git commit -q --amend -m $name } else { git commit -q -m $name }
      if ($LASTEXITCODE) { throw 'git commit ไม่ผ่าน' }
    }
    git fetch -q origin $main; if ($LASTEXITCODE) { throw 'ดึง master จาก GitHub ไม่ผ่าน' }
    $incoming = @(git log --format='%h %an: %s' "HEAD..origin/$main")
    git rebase -q "origin/$main"; if ($LASTEXITCODE) { git rebase --abort; throw "rebase $branch บน origin/$main ไม่ผ่าน (โค้ดชนกัน) · แก้เองแล้วรันใหม่" }
    if ($incoming) { "  รวมงานจาก GitHub ที่ยังไม่มีในเครื่อง (อยู่ในตัวทดสอบนี้ด้วย · ใส่ใน patch note):"; $incoming | ForEach-Object { "    $_" } }
  } finally { Pop-Location }
}

Push-Location $root
try {
  if (-not $SkipTests) { dotnet test NightCampMonitor.slnx -c Release; if ($LASTEXITCODE) { throw 'เทสไม่ผ่าน' } }
  dotnet publish src/NightCamp.App -c Release -r win-x64 --self-contained false -o dist; if ($LASTEXITCODE) { throw 'publish dist ไม่ผ่าน' }
  dotnet publish src/NightCamp.App -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o $payload
  if ($LASTEXITCODE) { throw 'publish ตัวติดตั้งไม่ผ่าน' }
  Copy-Item (Join-Path $PSScriptRoot 'วิธีใช้.md') $payload -Force
  # Inno Setup: ลงแบบผู้ใช้คนเดียว (เครื่องทีม) หรือลงทั้งเครื่อง (GitHub Actions ลงด้วย choco)
  $iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6", "${env:ProgramFiles(x86)}\Inno Setup 6", "$env:ProgramFiles\Inno Setup 6") |
    ForEach-Object { Join-Path $_ 'ISCC.exe' } | Where-Object { Test-Path $_ } | Select-Object -First 1
  if (-not $iscc) { throw 'ไม่เจอ Inno Setup 6 (ISCC.exe) · ติดตั้งก่อน' }
  & $iscc "/DAppVersion=$ver" (Join-Path $PSScriptRoot 'NightCampFarm.iss')
  if ($LASTEXITCODE) { throw 'ทำตัวติดตั้งไม่ผ่าน' }
} finally { Pop-Location }

foreach ($o in $old) { Remove-Item -LiteralPath $o.FullName -Recurse -Force } # (ตัวทดสอบรอบก่อนของเลขนี้)
New-Item -ItemType Directory $dest | Out-Null
Copy-Item (Join-Path $payload '..\NightCampFarm-Setup.exe') (Join-Path $dest "NightCampFarm-Setup-v$ver.exe")
Copy-Item (Join-Path $PSScriptRoot 'วิธีใช้.md') $dest
# PatchNote: เวอร์ชันนี้ก่อน แล้วตามด้วยเวอร์ชันเก่าทั้งหมด (ใหม่ → เก่า)
$all = Get-ChildItem (Join-Path $PSScriptRoot 'patchnotes') -Filter '*.md' | Where-Object { $_.BaseName -as [version] } |
  Where-Object { [version]$_.BaseName -le [version]$ver } | Sort-Object { [version]$_.BaseName } -Descending
$text = ($all | ForEach-Object {
  $l = @(Get-Content $_.FullName -Encoding UTF8)
  "## v$($_.BaseName) · $($l[0].Trim())`r`n`r`n" + (($l | Select-Object -Skip 1) -join "`r`n").Trim()
}) -join "`r`n`r`n"
[IO.File]::WriteAllText((Join-Path $dest 'PatchNote.md'), "# Night Camp Farm · บันทึกการอัปเดต`r`n`r`n$text`r`n", [Text.UTF8Encoding]::new($true))
Add-Type -AssemblyName System.IO.Compression.FileSystem
# zip สำหรับส่งเพื่อน: เก็บไว้ในโฟลเดอร์ของเวอร์ชันนั้นเอง (โฟลเดอร์ตัวแจกมีแค่โฟลเดอร์เวอร์ชัน ไม่รก)
$tmpZip = Join-Path ([IO.Path]::GetTempPath()) "NightCampFarm-v$ver.zip"
if (Test-Path $tmpZip) { Remove-Item $tmpZip -Force }
[IO.Compression.ZipFile]::CreateFromDirectory($dest, $tmpZip, [IO.Compression.CompressionLevel]::Optimal, $true)
$zip = Join-Path $dest "NightCampFarm-v$ver (ส่งเพื่อน).zip"
Move-Item $tmpZip $zip
"ตัวทดสอบ v$ver พร้อมแล้ว (ยังไม่ขึ้น GitHub)"
"  โฟลเดอร์: $dest"
"  zip:     $zip"
if ($git) { "  ทดสอบในเครื่องแล้วเจ้าของบอกว่าผ่าน → pwsh installer\release.ps1 -Publish" }
