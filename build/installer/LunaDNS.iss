; LunaDNS Setup (KH7). Gọi từ build/publish.ps1:
;   ISCC.exe /DAppVersion=0.9.0 /DPublishDir=<artifacts\publish\win-x64> /O<artifacts> LunaDNS.iss
#ifndef AppVersion
  #error Thiếu /DAppVersion
#endif
#ifndef PublishDir
  #error Thiếu /DPublishDir
#endif

[Setup]
AppId={{6F3C2B9E-1D4A-4E7B-9C55-5A0E8D2F7B31}
AppName=LunaDNS
AppVersion={#AppVersion}
AppVerName=LunaDNS {#AppVersion}
AppPublisher=LunaDNS
AppPublisherURL=https://github.com/lunavo/LunaDNS
DefaultDirName={autopf}\LunaDNS
; Thư mục cố định trong Program Files: --install-system từ chối chỗ khác (K7).
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
AppMutex=LunaDNS,Global\LunaDNS
CloseApplications=no
OutputBaseFilename=LunaDNS-Setup-{#AppVersion}
SetupIconFile=..\..\src\LunaDns.App\Assets\lunadns.ico
UninstallDisplayIcon={app}\LunaDNS.exe
UninstallDisplayName=LunaDNS
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
en.OldCleanupFailed=Không khôi phục được cấu hình mạng của bản LunaDNS đang cài (mã %1). Mở LunaDNS, bấm "Tắt hết & khôi phục", rồi chạy lại Setup. Chi tiết: %ProgramData%\LunaDNS\logs.
en.InstallSystemFailed=LunaDNS đã cài, nhưng chưa đăng ký được tác vụ dọn dẹp lúc khởi động máy (mã %1). App vẫn chạy được. Chạy lại Setup để thử lại. Chi tiết: %ProgramData%\LunaDNS\logs.
en.UninstallFailed=Chưa khôi phục được hết cấu hình mạng (mã %1), nên chưa gỡ LunaDNS. Xem hướng dẫn "Gỡ và dọn" (docs/guide/07) rồi thử lại.
en.LaunchApp=Mở LunaDNS

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\LunaDNS"; Filename: "{app}\LunaDNS.exe"

[Registry]
; 0.14 L2: AUMID cho toast do app tự ghi lúc hiện toast đầu tiên (HKCU của tài khoản chạy app nâng quyền).
; Setup không tạo khoá này, chỉ xoá khi gỡ.
Root: HKCU; Subkey: "Software\Classes\AppUserModelId\LunaDNS.App"; Flags: uninsdeletekey dontcreatekey

[Run]
; postinstall mặc định chạy bằng token thường của người dùng gốc; exe requireAdministrator thì CreateProcess
; báo lỗi 740. runascurrentuser kế thừa quyền admin của Setup (không hỏi UAC lần hai).
Filename: "{app}\LunaDNS.exe"; Description: "{cm:LaunchApp}"; Flags: postinstall nowait skipifsilent runascurrentuser
; Spec 0.15.0: cập nhật từ app (/UPDATEPID) chạy im lặng, nên mục trên (skipifsilent) bị bỏ qua; mở lại app ở đây.
; postinstall (không skipifsilent) để chạy SAU CurStepChanged(ssPostInstall) tức sau --install-system; mục [Run]
; không postinstall chạy TRƯỚC ssPostInstall.
Filename: "{app}\LunaDNS.exe"; Description: "{cm:LaunchApp}"; Flags: postinstall nowait runascurrentuser; Check: IsUpdate

[Code]
const
  SYNCHRONIZE = $00100000;
  WAIT_TIMEOUT = $00000102;
  UpdateWaitMs = 60000;

function OpenProcess(dwDesiredAccess: Cardinal; bInheritHandle: BOOL; dwProcessId: Cardinal): THandle;
  external 'OpenProcess@kernel32.dll stdcall';
function WaitForSingleObject(hHandle: THandle; dwMilliseconds: Cardinal): Cardinal;
  external 'WaitForSingleObject@kernel32.dll stdcall';
function CloseHandle(hObject: THandle): BOOL;
  external 'CloseHandle@kernel32.dll stdcall';

{ Spec 0.15.0: app chạy Setup với /UPDATEPID=<pid> ngay trước khi thoát. }
function IsUpdate(): Boolean;
begin
  Result := ExpandConstant('{param:UPDATEPID|}') <> '';
end;

{ Chờ app thoát hẳn (mutex nhả, LunaDNS.exe hết bị khoá). Inno gọi InitializeSetup TRƯỚC khi kiểm AppMutex
  (Setup.MainFunc.pas), nên khi tới đó mutex đã nhả. Quá 60 giây thì dừng, không đụng bản đang chạy. }
function InitializeSetup(): Boolean;
var
  Pid: Integer;
  H: THandle;
begin
  Result := True;
  if not IsUpdate() then Exit;
  Pid := StrToIntDef(ExpandConstant('{param:UPDATEPID|0}'), 0);
  if Pid <= 0 then
  begin
    Log('UPDATEPID không hợp lệ.');
    Result := False;
    Exit;
  end;
  H := OpenProcess(SYNCHRONIZE, False, Pid);
  if H = 0 then Exit; { đã thoát }
  try
    if WaitForSingleObject(H, UpdateWaitMs) = WAIT_TIMEOUT then
    begin
      Log('LunaDNS chưa thoát sau 60 giây, dừng cập nhật.');
      Result := False;
    end;
  finally
    CloseHandle(H);
  end;
end;

function RunLuna(const Exe, Args: String): Integer;
var
  Code: Integer;
begin
  if not Exec(Exe, Args, '', SW_HIDE, ewWaitUntilTerminated, Code) then
    Code := -1;
  Result := Code;
end;

{ K11: hoàn tác bằng exe cũ trước khi ghi đè. Không có bản cũ thì bỏ qua. }
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  OldExe: String;
  Code: Integer;
begin
  Result := '';
  OldExe := ExpandConstant('{app}\LunaDNS.exe');
  if FileExists(OldExe) then
  begin
    Code := RunLuna(OldExe, '--cleanup');
    if Code <> 0 then
      Result := FmtMessage(CustomMessage('OldCleanupFailed'), [IntToStr(Code)]);
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Code: Integer;
begin
  if CurStep = ssPostInstall then
  begin
    Code := RunLuna(ExpandConstant('{app}\LunaDNS.exe'), '--install-system');
    if Code <> 0 then
      SuppressibleMsgBox(FmtMessage(CustomMessage('InstallSystemFailed'), [IntToStr(Code)]), mbError, MB_OK, IDOK);
  end;
end;

{ Hoàn tác + xoá task + xoá %ProgramData%\LunaDNS trước khi xoá file. Lỗi thì dừng gỡ, giữ exe để thử lại. }
function InitializeUninstall(): Boolean;
var
  Code: Integer;
begin
  Result := True;
  Code := RunLuna(ExpandConstant('{app}\LunaDNS.exe'), '--uninstall');
  if Code <> 0 then
  begin
    MsgBox(FmtMessage(CustomMessage('UninstallFailed'), [IntToStr(Code)]), mbError, MB_OK);
    Result := False;
  end;
end;
