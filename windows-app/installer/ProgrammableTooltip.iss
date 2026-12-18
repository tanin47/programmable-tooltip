; The Windows installer, built with Inno Setup 6.3 or later by build-installer.ps1, which passes:
;   AppVersion  e.g. 5.3.0
;   Arch        x64 or arm64
;   AppDir      the folder with the published ProgrammableTooltip.exe
;   OutputDir   where to write the installer
;   Sign        (optional) sign the uninstaller and the installer with the "tipsign" sign tool, given with /S

#ifndef AppVersion
  #error Pass /DAppVersion=<version>, e.g. with build-installer.ps1
#endif
#ifndef Arch
  #error Pass /DArch=x64 or /DArch=arm64
#endif

#define AppName "Programmable Tooltip"
#define AppExe "ProgrammableTooltip.exe"

[Setup]
; Never change the AppId: Windows uses it to tell that a new version replaces the installed one.
AppId={{336CB59D-A3AD-461A-9E25-38DB2E8A0FB0}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=Tanin Na Nakorn
AppPublisherURL=https://github.com/tanin47/programmable-tooltip
AppSupportURL=https://github.com/tanin47/programmable-tooltip/issues
VersionInfoVersion={#AppVersion}
; Installs for the current user, without asking for admin rights, like the Run key that starts it at sign-in.
PrivilegesRequired=lowest
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
DisableDirPage=auto
MinVersion=10.0.17763
#if Arch == "arm64"
ArchitecturesAllowed=arm64
ArchitecturesInstallIn64BitMode=arm64
#else
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
#endif
SetupIconFile=..\src\Tip.App\Assets\app.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
OutputDir={#OutputDir}
OutputBaseFilename=ProgrammableTooltip-{#AppVersion}-{#Arch}-Setup
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
; Closes a running Tip so its .exe can be replaced.
CloseApplications=force
RestartApplications=no
#ifdef Sign
SignTool=tipsign
SignedUninstaller=yes
#endif

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Files]
Source: "{#AppDir}\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"

[Run]
; The first start also turns on starting at sign-in, as Tip does on its first launch.
Filename: "{app}\{#AppExe}"; Description: "Start {#AppName}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/f /im {#AppExe}"; Flags: runhidden; RunOnceId: "StopTip"

[Code]
// Tip adds itself to the Run key when it starts at sign-in. Don't leave that pointing at a removed program.
// Settings and the provider script stay, so reinstalling keeps them.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
  begin
    RegDeleteValue(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Run', 'ProgrammableTooltip');
    RegDeleteValue(HKEY_CURRENT_USER,
      'Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run', 'ProgrammableTooltip');
  end;
end;
