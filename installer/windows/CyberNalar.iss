; Installer Windows CyberNalar (Inno Setup). Dibangun oleh .github/workflows/release.yml:
;   iscc /DAppVersion=0.1.0-rc.1 /DNumericVersion=0.1.0.1 /DPublishDir=<publish> /DOutputDir=<out> CyberNalar.iss
;
; Instalasi per pengguna tanpa hak administrator ke %LOCALAPPDATA%\Programs\CyberNalar.
; Data pengguna ada terpisah di %LOCALAPPDATA%\CyberNalar dan TIDAK dihapus saat uninstall kecuali
; pengguna memilihnya (dialog uninstall) atau uninstall senyap dijalankan dengan /DELETEUSERDATA.

#ifndef AppVersion
  #error AppVersion wajib diisi (/DAppVersion=...)
#endif
#ifndef NumericVersion
  #error NumericVersion wajib diisi (/DNumericVersion=a.b.c.d)
#endif
#ifndef PublishDir
  #error PublishDir wajib diisi
#endif
#ifndef OutputDir
  #define OutputDir "out"
#endif

[Setup]
; AppId tetap untuk semua versi agar upgrade menggantikan instalasi lama.
AppId={{6F4B1C2E-9D3A-4E7B-8C21-5A0F3D9E7B14}
AppName=CyberNalar
AppVersion={#AppVersion}
AppVerName=CyberNalar {#AppVersion}
AppPublisher=Samin Arizal
AppPublisherURL=https://github.com/saminarizal/cybernalar
AppSupportURL=https://github.com/saminarizal/cybernalar/issues
AppUpdatesURL=https://github.com/saminarizal/cybernalar/releases
AppCopyright=Copyright 2026 Samin Arizal and CyberNalar contributors
VersionInfoVersion={#NumericVersion}
VersionInfoProductVersion={#NumericVersion}
VersionInfoProductTextVersion={#AppVersion}
VersionInfoDescription=CyberNalar Setup
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=commandline
DefaultDirName={autopf}\CyberNalar
DisableProgramGroupPage=yes
DefaultGroupName=CyberNalar
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; .NET 10: Windows 10 1809 (LTSC) ke atas; Windows 11 disarankan.
MinVersion=10.0.17763
SetupIconFile=..\..\assets\brand\derived\cybernalar.ico
UninstallDisplayIcon={app}\CyberNalar.exe
UninstallDisplayName=CyberNalar {#AppVersion}
WizardStyle=modern
LicenseFile=..\..\LICENSE
OutputDir={#OutputDir}
OutputBaseFilename=CyberNalar-{#AppVersion}-win-x64-setup
Compression=lzma2/max
SolidCompression=yes
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Buat pintasan di Desktop / Create a desktop shortcut"; GroupDescription: "Pintasan / Shortcuts:"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\CyberNalar"; Filename: "{app}\CyberNalar.exe"; WorkingDir: "{app}"; Comment: "Asesmen keamanan aplikasi berbantuan AI"
Name: "{autodesktop}\CyberNalar"; Filename: "{app}\CyberNalar.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\CyberNalar.exe"; Description: "Jalankan CyberNalar / Launch CyberNalar"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; Folder aplikasi saja; data pengguna ditangani di [Code].
Type: filesandordirs; Name: "{app}"

[Code]
function UserDataDir(): String;
begin
  Result := ExpandConstant('{localappdata}\CyberNalar');
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DeleteData: Boolean;
begin
  if (CurUninstallStep = usPostUninstall) and DirExists(UserDataDir()) then
  begin
    if UninstallSilent() then
      DeleteData := Pos('/DELETEUSERDATA', Uppercase(GetCmdTail())) > 0
    else
      DeleteData := MsgBox(
        'Hapus juga data CyberNalar di ' + UserDataDir() + '?' + #13#10 + #13#10 +
        'Folder ini berisi preferensi, log, dan workspace di lokasi bawaan (termasuk temuan dan bukti asesmen). ' +
        'Workspace yang Anda simpan di folder lain tidak disentuh. Data yang dihapus tidak dapat dikembalikan; ' +
        'buat cadangan dari aplikasi bila perlu.' + #13#10 + #13#10 +
        'Also delete CyberNalar data (preferences, logs, default workspaces)? This cannot be undone.',
        mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES;
    if DeleteData then
      DelTree(UserDataDir(), True, True, True);
  end;
end;
