[Setup]
AppId=Leshanchiks.ClipKey
AppName=ClipKey
AppVersion=1.0.1
AppPublisher=Leshanchiks
AppPublisherURL=https://github.com/Leshanchiks/ClipKey
DefaultDirName={localappdata}\Programs\ClipKey
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.22000
WizardStyle=modern
DisableProgramGroupPage=yes
AllowNoIcons=yes
OutputDir=bin
OutputBaseFilename=ClipKey-Setup-x64
SetupIconFile=src\ClipKey.ico
UninstallDisplayIcon={app}\ClipKey.exe
CloseApplications=no
Compression=lzma2

[Languages]
Name: "ru"; MessagesFile: "compiler:Languages\Russian.isl"

[Tasks]
Name: "desktopicon"; Description: "Создать ярлык на рабочем столе"

[Files]
Source: "bin\ClipKey.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "bin\ClipKey-Indigo.ico"; DestDir: "{app}"; Flags: ignoreversion
Source: "bin\Microsoft.Web.WebView2.Core.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "bin\Microsoft.Web.WebView2.WinForms.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "bin\WebView2Loader.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "bin\NAudio.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "notices\*"; DestDir: "{app}\notices"; Flags: ignoreversion
Source: "bin\MicrosoftEdgeWebview2Setup.exe"; Flags: dontcopy
Source: "{tmp}\ffmpeg-9.0.2-essentials_build\bin\ffmpeg.exe"; DestDir: "{app}"; Flags: external ignoreversion; ExternalSize: 105423872

[Icons]
Name: "{userprograms}\ClipKey"; Filename: "{app}\ClipKey.exe"; Check: not WizardNoIcons
Name: "{userdesktop}\ClipKey"; Filename: "{app}\ClipKey.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\ClipKey.exe"; Description: "Запустить ClipKey"; Flags: postinstall nowait skipifsilent

[Code]
const
  RuntimeKey = 'Software\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}';
  ArchiveName = 'ffmpeg-9.0.2-essentials_build.zip';
  ArchiveHash = '60f467265b1e312373dbcd92200c2618a74850f98d3d078e94296bb3fa2047ba';
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
var
  Download: TDownloadWizardPage;

procedure InitializeWizard;
begin
  Download := CreateDownloadPage('Загрузка FFmpeg', 'Загрузка и проверка архива для записи экрана', nil);
end;

function HasRuntime: Boolean;
var V: String;
begin
  Result := RegQueryStringValue(HKLM32, RuntimeKey, 'pv', V) and (V <> '') and (V <> '0.0.0.0');
  if not Result then
    Result := RegQueryStringValue(HKCU, RuntimeKey, 'pv', V) and (V <> '') and (V <> '0.0.0.0');
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var Code: Integer;
begin
  Result := '';
  if FileExists(ExpandConstant('{app}\ClipKey.exe')) and CheckForMutexes('Local\ClipKey.Recorder.v1') then begin
    Result := 'Завершите запись и выберите «Выйти» в меню ClipKey в трее.';
    Exit;
  end;
  Download.Clear;
  Download.Add('https://github.com/GyanD/codexffmpeg/releases/download/9.0.2/' + ArchiveName, ArchiveName, ArchiveHash);
  Download.Show;
  try
    try
      Download.Download;
    except
      Result := 'Не удалось загрузить FFmpeg. ' + GetExceptionMessage;
      Exit;
    end;
  finally
    Download.Hide;
  end;
  if not Exec(ExpandConstant('{sys}\tar.exe'), '-xf ' + ArchiveName + ' ffmpeg-9.0.2-essentials_build/bin/ffmpeg.exe', ExpandConstant('{tmp}'), SW_HIDE, ewWaitUntilTerminated, Code) or (Code <> 0) then begin
    Result := 'Не удалось распаковать FFmpeg.';
    Exit;
  end;
  if not HasRuntime then begin
    ExtractTemporaryFile('MicrosoftEdgeWebview2Setup.exe');
    if not Exec(ExpandConstant('{tmp}\MicrosoftEdgeWebview2Setup.exe'), '/silent /install', '', SW_HIDE, ewWaitUntilTerminated, Code) or not HasRuntime then
      Result := 'Не удалось установить Microsoft Edge WebView2 Runtime. Проверьте подключение к интернету.';
  end;
end;

procedure CurUninstallStepChanged(Step: TUninstallStep);
var Value: String;
begin
  if Step = usUninstall then
    if RegQueryStringValue(HKCU, RunKey, 'ClipKey', Value) and (Value = ExpandConstant('"{app}\ClipKey.exe" --tray')) then
      RegDeleteValue(HKCU, RunKey, 'ClipKey');
end;
