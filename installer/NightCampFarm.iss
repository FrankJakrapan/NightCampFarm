; Night Camp Farm installer (Inno Setup 6)
; Build: publish the standalone app into D:\NightCampFarm\release\NightCampFarm first, then
;   "%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe" installer\NightCampFarm.iss
; Installs per user (no admin): the app keeps its data in a "data" folder next to the exe,
; so it must live somewhere the user can write, not C:\Program Files.

#define AppName "Night Camp Farm"
; เลขเวอร์ชัน: installer\release.ps1 ส่งเลขจาก Directory.Build.props มาให้ (/DAppVersion=x.y.z)
#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#define AppExe "NightCamp.App.exe"
#define Payload "..\..\release\NightCampFarm"

[Setup]
AppId={{6C1E7F7A-3B5D-4E0B-9C2A-8F41D2B7A913}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=Night Camp Farm
DefaultDirName={autopf}\NightCampFarm
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
SetupIconFile=..\src\NightCamp.App\app.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
OutputDir=..\..\release
OutputBaseFilename=NightCampFarm-Setup
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
; ชุดที่สองอยู่ใน {app}\ID2 (ตั้งค่าและล็อกอินของตัวเองใน ID2\data) · setup จำที่ติ๊กไว้ รอบหน้าอัปเดตให้ทั้งสองชุด
Name: "second"; Description: "ติดตั้งชุดที่สองด้วย (ตั้งค่าและล็อกอินแยกกัน มีไอคอนของตัวเอง)"; GroupDescription: "เล่น 2 ไอดีพร้อมกัน:"; Flags: unchecked

[Files]
Source: "{#Payload}\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Payload}\maps.json"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Payload}\วิธีใช้.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Payload}\{#AppExe}"; DestDir: "{app}\ID2"; Flags: ignoreversion; Check: WantSecond
Source: "{#Payload}\maps.json"; DestDir: "{app}\ID2"; Flags: ignoreversion; Check: WantSecond
; ชื่อเริ่มต้นของชุด แอปอ่านตอนเปิดครั้งแรก (แก้ชื่อทีหลังได้ในแอป)
Source: "instance-2.txt"; DestDir: "{app}\ID2"; DestName: "instance.txt"; Flags: ignoreversion; Check: WantSecond

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"
; วิธีใช้เป็น .md: เปิดด้วย Notepad ตรง ๆ (เครื่องที่ไม่มีโปรแกรมเปิด .md จะได้ไม่ขึ้นถามหาโปรแกรม)
Name: "{autoprograms}\วิธีใช้ {#AppName}"; Filename: "{win}\notepad.exe"; Parameters: """{app}\วิธีใช้.md"""
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"; Tasks: desktopicon
; เปิดเบราว์เซอร์เกมของแอปให้เล่นเอง (ตั้งค่าเกม/ล็อกอินอยู่ในโปรไฟล์นี้ตลอด) แอปเกาะหน้าต่างนี้ตอนกดเริ่มฟาร์ม
Name: "{autoprograms}\เล่น Night Camp"; Filename: "{app}\{#AppExe}"; Parameters: "--play"; WorkingDir: "{app}"
Name: "{autodesktop}\เล่น Night Camp"; Filename: "{app}\{#AppExe}"; Parameters: "--play"; WorkingDir: "{app}"; Tasks: desktopicon
Name: "{autoprograms}\{#AppName} (ไอดี 2)"; Filename: "{app}\ID2\{#AppExe}"; WorkingDir: "{app}\ID2"; Check: WantSecond
Name: "{autodesktop}\{#AppName} (ไอดี 2)"; Filename: "{app}\ID2\{#AppExe}"; WorkingDir: "{app}\ID2"; Tasks: desktopicon; Check: WantSecond
Name: "{autoprograms}\เล่น Night Camp (ไอดี 2)"; Filename: "{app}\ID2\{#AppExe}"; Parameters: "--play"; WorkingDir: "{app}\ID2"; Check: WantSecond
Name: "{autodesktop}\เล่น Night Camp (ไอดี 2)"; Filename: "{app}\ID2\{#AppExe}"; Parameters: "--play"; WorkingDir: "{app}\ID2"; Tasks: desktopicon; Check: WantSecond

[InstallDelete]
; ลงทับเวอร์ชันที่ยังเป็น .txt
Type: files; Name: "{app}\วิธีใช้.txt"

[Run]
Filename: "{win}\notepad.exe"; Parameters: """{app}\วิธีใช้.md"""; Description: "เปิดวิธีใช้"; Flags: nowait postinstall skipifsilent
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; WorkingDir: "{app}"; Flags: nowait postinstall skipifsilent
; กดอัปเดตจากในแอป: แอปส่ง /OPENAFTER มา = เปิดชุดที่เคยเปิดอยู่กลับมาให้
Filename: "{app}\{#AppExe}"; Parameters: "--updated"; WorkingDir: "{app}"; Flags: nowait; Check: OpenAfter('main')
Filename: "{app}\ID2\{#AppExe}"; Parameters: "--updated"; WorkingDir: "{app}\ID2"; Flags: nowait; Check: OpenAfter('second')

[Code]
// ติ๊กชุดที่สองไว้ หรือเคยติดตั้งไว้แล้ว (ไม่ติ๊กรอบนี้ก็ยังอัปเดตให้ ไม่ปล่อยให้ค้างเวอร์ชันเก่า)
function WantSecond: Boolean;
begin
  Result := WizardIsTaskSelected('second') or FileExists(ExpandConstant('{app}\ID2\{#AppExe}'));
end;

function OpenAfter(Which: String): Boolean;
begin
  Result := Pos(Which, ExpandConstant('{param:OPENAFTER|}')) > 0;
end;

// การตั้งค่า บันทึก และการล็อกอินเกมอยู่ใน {app}\data: ถามก่อนลบ (ติดตั้งใหม่ทีหลังจะได้ไม่ต้องตั้งค่าใหม่)
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if (CurUninstallStep = usPostUninstall) and (DirExists(ExpandConstant('{app}\data')) or DirExists(ExpandConstant('{app}\ID2\data'))) then
    if UninstallSilent or
       (MsgBox('ลบการตั้งค่า บันทึก และการล็อกอินเกมของ Night Camp Farm ด้วยไหม?' + #13#10#13#10 +
               'เลือก No ถ้าจะติดตั้งกลับมาใช้ใหม่โดยไม่ต้องตั้งค่าใหม่', mbConfirmation, MB_YESNO) = IDYES) then
      DelTree(ExpandConstant('{app}'), True, True, True);
end;
