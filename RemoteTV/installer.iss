; Installer Remote TV (Inno Setup). Dipasang per-pengguna: tidak butuh hak admin, tanpa PowerShell, tanpa kunci Run di registry.
[Setup]
AppName=Remote TV
AppVersion=1.0
AppPublisher=AGI
DefaultDirName={localappdata}\Programs\RemoteTV
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\installer_out
OutputBaseFilename=RemoteTV-Setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
UninstallDisplayIcon={app}\RemoteTV.exe
AppMutex=RemoteTV_SingleInstance_AGI
CloseApplications=no

[Languages]
Name: "id"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "autostart"; Description: "Jalankan otomatis (di system tray) saat Windows menyala"; Flags: checkedonce
Name: "desktopicon"; Description: "Buat ikon di Desktop"; Flags: unchecked

[Files]
Source: "..\dist\RemoteTV\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion

[Icons]
Name: "{userprograms}\Remote TV"; Filename: "{app}\RemoteTV.exe"
Name: "{userdesktop}\Remote TV"; Filename: "{app}\RemoteTV.exe"; Tasks: desktopicon
Name: "{userstartup}\Remote TV (Pengawas)"; Filename: "{app}\RemoteTV.exe"; Parameters: "--pengawas"; Tasks: autostart

[Run]
Filename: "{app}\RemoteTV.exe"; Description: "Jalankan Remote TV sekarang"; Flags: postinstall nowait skipifsilent
