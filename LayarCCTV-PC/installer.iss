; Installer Layar CCTV PC (Inno Setup). Per-pengguna: tidak butuh hak admin, tanpa PowerShell.
[Setup]
AppName=Layar CCTV PC
AppVersion=1.0
AppPublisher=AGI
DefaultDirName={localappdata}\Programs\LayarCCTV-PC
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\installer_out
OutputBaseFilename=LayarCCTV-PC-Setup
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
UninstallDisplayIcon={app}\LayarCCTV.exe
AppMutex=LayarCCTV_PC_SingleInstance_AGI
CloseApplications=no

[Languages]
Name: "id"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "autostart"; Description: "Jalankan otomatis saat Windows menyala"; Flags: checkedonce
Name: "desktopicon"; Description: "Buat ikon di Desktop"; Flags: checkedonce

[Files]
Source: "..\dist\LayarCCTV-PC\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion

[Icons]
Name: "{userprograms}\Layar CCTV PC"; Filename: "{app}\LayarCCTV.exe"
Name: "{userdesktop}\Layar CCTV PC"; Filename: "{app}\LayarCCTV.exe"; Tasks: desktopicon
Name: "{userstartup}\Layar CCTV PC"; Filename: "{app}\LayarCCTV.exe"; Tasks: autostart

[Run]
Filename: "{app}\LayarCCTV.exe"; Description: "Jalankan Layar CCTV sekarang"; Flags: postinstall nowait skipifsilent
