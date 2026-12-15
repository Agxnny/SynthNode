; SynthNode Windows installer (Inno Setup 6).
;
; Per-user installation: no administrator rights, installs to %LOCALAPPDATA%\Programs\SynthNode.
; Application data (database, settings, pairing credentials) lives in %LOCALAPPDATA%\SynthNode and
; is never written or removed by this installer, so updates and reinstalls keep configuration and
; pairings. The installer is unsigned in this prototype; see docs/development/BUILD_AND_PACKAGING.md.
;
; Build (from the repository root, after `dotnet publish`, see build-installer.ps1):
;   iscc /DAppVersion=0.1.0 /DPublishDir=..\..\artifacts\publish\win-x64 packaging\windows\SynthNode.iss

#ifndef AppVersion
  #define AppVersion "0.1.0"
#endif
#ifndef PublishDir
  #define PublishDir "..\..\artifacts\publish\win-x64"
#endif
#ifndef OutputDir
  #define OutputDir "..\..\artifacts\installer"
#endif

[Setup]
; Fixed AppId: Windows uses it to recognise updates of the same application. Never change it.
AppId={{6F3A2C1E-8B7D-4E59-9C2A-5D1E0B7A4F63}
AppName=SynthNode
AppVersion={#AppVersion}
AppVerName=SynthNode {#AppVersion} (prototype)
AppPublisher=SynthNode contributors
AppPublisherURL=https://github.com/Agxnny/SynthNode
AppSupportURL=https://github.com/Agxnny/SynthNode/issues
LicenseFile=..\..\LICENSE
DefaultDirName={localappdata}\Programs\SynthNode
DefaultGroupName=SynthNode
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir={#OutputDir}
OutputBaseFilename=SynthNode-{#AppVersion}-win-x64-setup
SetupIconFile=..\..\src\desktop\SynthNode.Desktop\Assets\synthnode.ico
UninstallDisplayIcon={app}\SynthNode.exe
UninstallDisplayName=SynthNode
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
UsePreviousAppDir=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
; The self-contained publish output: .NET runtime, Avalonia and the embedded Bitburner runtime scripts.
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion
Source: "THIRD_PARTY_NOTICES.txt"; DestDir: "{app}"; Flags: ignoreversion

[InstallDelete]
; Remove files of the previous version of the application folder only (never user data).
Type: filesandordirs; Name: "{app}\*.dll"

[Icons]
Name: "{autoprograms}\SynthNode"; Filename: "{app}\SynthNode.exe"; WorkingDir: "{app}"
Name: "{autodesktop}\SynthNode"; Filename: "{app}\SynthNode.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\SynthNode.exe"; Description: "{cm:LaunchProgram,SynthNode}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; Only the application folder. %LOCALAPPDATA%\SynthNode (settings, history, pairing credentials) is kept;
; docs/user/INSTALL.md explains how to remove it.
Type: dirifempty; Name: "{app}"
