#ifndef ReleaseVersion
  #define ReleaseVersion "0.1.0"
#endif

#define AppName "浮窗演示"
#define RuntimeDir "..\dist\FloatPresenter"

[Setup]
AppId={{54AB5225-AF55-444D-9914-A49F64286FF4}
AppName={#AppName}
AppVersion={#ReleaseVersion}
AppPublisher=Stream-L
AppPublisherURL=https://github.com/Stream-L/FloatPresenter
AppSupportURL=https://github.com/Stream-L/FloatPresenter/issues
AppUpdatesURL=https://github.com/Stream-L/FloatPresenter/releases
DefaultDirName={localappdata}\Programs\FloatPresenter
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
OutputBaseFilename=FloatPresenter-{#ReleaseVersion}-windows-x64-setup
VersionInfoVersion={#ReleaseVersion}
VersionInfoDescription=FloatPresenter Windows Setup
UninstallDisplayIcon={app}\FloatPresenter.exe
Compression=lzma2
SolidCompression=yes
WizardStyle=modern

[Languages]
#ifdef ChineseMessages
Name: "chinesesimplified"; MessagesFile: "{#ChineseMessages}"
#endif
Name: "english"; MessagesFile: "compiler:Default.isl"

[Files]
Source: "{#RuntimeDir}\FloatPresenter.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#RuntimeDir}\README.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#RuntimeDir}\docs\*"; DestDir: "{app}\docs"; Flags: ignoreversion recursesubdirs
Source: "{#RuntimeDir}\examples\*"; DestDir: "{app}\examples"; Flags: ignoreversion recursesubdirs
Source: "{#RuntimeDir}\fonts\*"; DestDir: "{app}\fonts"; Flags: ignoreversion recursesubdirs
Source: "{#RuntimeDir}\tools\ImportSlides.py"; DestDir: "{app}\tools"; Flags: ignoreversion
Source: "{#RuntimeDir}\tools\html-pages.lua"; DestDir: "{app}\tools"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\FloatPresenter.exe"; WorkingDir: "{app}"

[Run]
Filename: "{app}\FloatPresenter.exe"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent
