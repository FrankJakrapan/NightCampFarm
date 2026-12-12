# ออกเวอร์ชันใหม่ของ Night Camp Farm: ทำโฟลเดอร์ใหม่ (ตัวติดตั้ง + zip ส่งเพื่อน + PatchNote.md) ใน D:\NightCampFarm-ตัวแจก (ไม่ลบ/ไม่ทับเวอร์ชันเก่า)
# วิธีออกตัวใหม่
#   1) เพิ่มเลข <Version> ใน Directory.Build.props (ฟีเจอร์ใหม่: 1.1.0 · แก้บั๊ก: 1.0.1)
#   2) เขียน installer\patchnotes\<เลข>.md  บรรทัดแรก = เรื่องของเวอร์ชันนี้สั้น ๆ (ใช้ตั้งชื่อโฟลเดอร์) บรรทัดต่อไป = รายละเอียด
#   3) pwsh installer\release.ps1          (-SkipTests = ไม่รันเทส · -NoGit = ไม่ขึ้น GitHub)
#   ก่อน build: commit โค้ดทั้งหมดบน branch งาน (อยู่ master = แตก release/v<เลข> ให้) เป็น "v<เลข> - <เรื่อง>" → rebase บน master ล่าสุด
#   → master เลื่อนตามแบบ fast-forward (ตัวติดตั้งจึงตรงกับแท็ก) · ออกเสร็จแล้ว ติดแท็ก v<เลข> push ขึ้น GitHub และทำหน้า Release แนบตัวติดตั้ง
param([string]$Out = 'D:\NightCampFarm-ตัวแจก', [switch]$SkipTests, [switch]$NoGit)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$payload = [IO.Path]::GetFullPath((Join-Path $root '..\release\NightCampFarm'))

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
New-Item -ItemType Directory -Force $Out | Out-Null
$old = @(Get-ChildItem -LiteralPath $Out -Directory | Where-Object { $_.Name -like "v$ver *" -or $_.Name -eq "v$ver" })
if ($old) { throw "มีเวอร์ชัน $ver แล้ว ($($old[0].Name)) · เพิ่มเลขเวอร์ชันก่อน (ไม่ทับของเก่า)" }
# โฟลเดอร์ตัวแจกเก่าอาจย้ายออกไปแล้ว: เช็กแท็กใน git ด้วย (เวอร์ชันเก่าทั้งหมดอยู่บน GitHub Releases)
if (-not $NoGit -and (Test-Path (Join-Path $root '.git'))) {
  git -C $root rev-parse -q --verify "refs/tags/v$ver" | Out-Null
  if (-not $LASTEXITCODE) { throw "มีแท็ก v$ver ใน git แล้ว · เพิ่มเลขเวอร์ชันก่อน (ไม่ทับของเก่า)" }
}

# git ก่อน build (ตัวติดตั้งต้องตรงกับแท็ก: เคย build ก่อนแล้วค่อย rebase = งานที่ทีมรวมบน GitHub เข้าแท็กแต่ไม่อยู่ในตัวติดตั้ง)
# ทำงานบน branch แยก: commit บน branch → rebase บน master ล่าสุดจาก GitHub → master เลื่อนตาม (fast-forward) · อยู่ master อยู่แล้ว = แตก release/v<เลข> ให้ก่อน
$git = -not $NoGit -and (Test-Path (Join-Path $root '.git'))
if ($git) {
  Push-Location $root
  try {
    $main = 'master'
    $branch = (git branch --show-current).Trim()
    if (-not $branch) { throw 'git ไม่ได้อยู่บน branch (detached HEAD)' }
    if ($branch -eq $main) { $branch = "release/v$ver"; git switch -q -c $branch; if ($LASTEXITCODE) { throw "แตก branch $branch ไม่ผ่าน" } }
    git add -A; if ($LASTEXITCODE) { throw 'git add ไม่ผ่าน' }
    git diff --cached --quiet
    if ($LASTEXITCODE) { git commit -q -m $name; if ($LASTEXITCODE) { throw 'git commit ไม่ผ่าน' } }
    git fetch -q origin $main; if ($LASTEXITCODE) { throw 'ดึง master จาก GitHub ไม่ผ่าน' }
    $incoming = @(git log --format='%h %an: %s' "HEAD..origin/$main")
    git rebase -q "origin/$main"; if ($LASTEXITCODE) { git rebase --abort; throw "rebase $branch บน origin/$main ไม่ผ่าน (โค้ดชนกัน) · แก้เองแล้วรันใหม่" }
    git switch -q $main; if ($LASTEXITCODE) { throw "สลับไป $main ไม่ผ่าน" }
    git merge -q --ff-only $branch; if ($LASTEXITCODE) { throw "รวม $branch เข้า $main แบบ fast-forward ไม่ได้" }
    git branch -q -d $branch
    if ($incoming) { "  รวมงานจาก GitHub ที่ยังไม่มีในเครื่อง (อยู่ในตัวติดตั้งนี้ด้วย · ใส่ใน patch note):"; $incoming | ForEach-Object { "    $_" } }
  } finally { Pop-Location }
}

Push-Location $root
try {
  if (-not $SkipTests) { dotnet test NightCampMonitor.slnx -c Release; if ($LASTEXITCODE) { throw 'เทสไม่ผ่าน' } }
  dotnet publish src/NightCamp.App -c Release -r win-x64 --self-contained false -o dist; if ($LASTEXITCODE) { throw 'publish dist ไม่ผ่าน' }
  dotnet publish src/NightCamp.App -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o $payload
  if ($LASTEXITCODE) { throw 'publish ตัวติดตั้งไม่ผ่าน' }
  Copy-Item (Join-Path $PSScriptRoot 'วิธีใช้.md') $payload -Force
  & "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" "/DAppVersion=$ver" (Join-Path $PSScriptRoot 'NightCampFarm.iss')
  if ($LASTEXITCODE) { throw 'ทำตัวติดตั้งไม่ผ่าน' }
} finally { Pop-Location }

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
"ออกเวอร์ชัน $ver แล้ว"
"  โฟลเดอร์: $dest"
"  zip:     $zip"

# GitHub: 1 เวอร์ชัน = 1 commit + แท็ก + หน้า Release (แนบตัวติดตั้ง) · commit/rebase ทำไว้ก่อน build แล้ว (ด้านบน)
if ($git) {
  Push-Location $root
  try {
    git tag -a "v$ver" -m $name; if ($LASTEXITCODE) { throw "ติดแท็ก v$ver ไม่ผ่าน" }
    git push -q origin $main "v$ver"; if ($LASTEXITCODE) { throw 'push ขึ้น GitHub ไม่ผ่าน' }
    $body = [IO.Path]::GetTempFileName()
    [IO.File]::WriteAllText($body, (($note | Select-Object -Skip 1) -join "`n").Trim() + "`n", [Text.UTF8Encoding]::new($false))
    gh release create "v$ver" (Join-Path $dest "NightCampFarm-Setup-v$ver.exe") --title $name --notes-file $body --latest
    if ($LASTEXITCODE) { throw 'ทำหน้า Release บน GitHub ไม่ผ่าน' }
    Remove-Item $body -Force
    "  GitHub:  แท็ก v$ver + หน้า Release แล้ว"
  } finally { Pop-Location }
}
