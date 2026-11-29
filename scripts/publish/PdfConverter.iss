; PDF Converter — Inno Setup スクリプト
; ビルド例:
;   iscc /DAppVersion=x.x.x /DPlatform=x64 /DSourceDir="..\..\src\PdfConverter\bin\x64\publish" PdfConverter.iss
;
; AppVersion は必須です。通常は build-installer.ps1 が AssemblyInfo.cs から取得して渡します。
; SourceDir は dotnet publish (self-contained) の出力です。.NET ランタイムを同梱するため事前インストールは不要です。
;
; 管理者権限を要求しないユーザー単位インストール（PrivilegesRequired=lowest）。
; UAC の昇格ダイアログ（「不明な発行元」）を表示させない構成です。

#ifndef AppVersion
  #error AppVersion is required. Pass /DAppVersion=x.y.z (e.g. via scripts\publish\build-installer.ps1).
#endif

#ifndef Platform
  #define Platform "x64"
#endif

#ifndef SourceDir
  #if Platform == "x86"
    #define SourceDir "..\..\src\PdfConverter\bin\x86\publish"
  #else
    #define SourceDir "..\..\src\PdfConverter\bin\x64\publish"
  #endif
#endif

#define MyAppName "PDF Converter"
#define MyAppPublisher "GnudMna"
#define MyAppExeName "PDF Converter.exe"
#define MyAppId "{{39D6BFFD-74AB-42F6-93F5-0CA2CCBE1506}"

[Setup]
AppId={#MyAppId}
AppName={#MyAppName}
AppVersion={#AppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={localappdata}\Programs\{#MyAppName}
DefaultGroupName={#MyAppName}
AllowNoIcons=no
DisableProgramGroupPage=yes
LicenseFile=..\..\LICENSE
OutputDir=..\..\dist
OutputBaseFilename=PdfConverter-{#AppVersion}-{#Platform}-setup
SetupIconFile=..\..\src\PdfConverter\Assets\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=lowest
; ファイルの関連付けを登録・削除したことを、インストール・アンインストールの完了時にエクスプローラーへ通知する
ChangesAssociations=yes
ArchitecturesAllowed={#Platform}compatible
ArchitecturesInstallIn64BitMode={#Platform}compatible
MinVersion=10.0
VersionInfoVersion={#AppVersion}.0
VersionInfoCompany={#MyAppPublisher}
VersionInfoDescription={#MyAppName} セットアップ
VersionInfoProductName={#MyAppName}
VersionInfoProductVersion={#AppVersion}

[Languages]
Name: "japanese"; MessagesFile: "compiler:Languages\Japanese.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "fileassoc"; Description: "PDF / Word (.pdf, .doc, .docx) をこのアプリで開けるように登録する"; GroupDescription: "ファイルの関連付け:"; Flags: unchecked

[InstallDelete]
; 利用者向けドキュメントは mdBook の静的ファイル名にハッシュが付くため、更新時に旧版のファイルが残らないよう作り直す
Type: filesandordirs; Name: "{app}\docs"

[Files]
; THIRD-PARTY-NOTICES.txt と docs\ (利用者向けドキュメント) は build-installer.ps1 がビルド出力へ生成します
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
; 本アプリの使用許諾 (ウィザードでも LicenseFile として表示する)。メモ帳で開けるよう拡張子を付ける
Source: "..\..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion

[Icons]
; スタートメニューの「PDF Converter」フォルダー (%AppData%\Microsoft\Windows\Start Menu\Programs\PDF Converter)
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Comment: "PDF のページを画像へ変換"
Name: "{group}\{#MyAppName} ドキュメント"; Filename: "{app}\docs\index.html"; Comment: "{#MyAppName} の使い方・コマンドライン・トラブルシューティング"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

; 「プログラムから開く」に表示するための ProgID
#define MyProgId "PdfConverter.Document"

[Registry]
; ファイルの種類・アプリの登録は HKCU (または HKLM) の Software\Classes に書く (Windows はこれを HKEY_CLASSES_ROOT として参照する)
; スタートメニュー検索・アプリ一覧用の登録
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}"; ValueType: string; ValueName: "FriendlyAppName"; ValueData: "{#MyAppName}"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\{#MyAppExeName},0"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Flags: uninsdeletekey
; ファイル関連付け (オプション)。OpenWithProgids の値名には ProgID を指定する
Root: HKA; Subkey: "Software\Classes\{#MyProgId}"; ValueType: string; ValueName: ""; ValueData: "{#MyAppName} 文書"; Tasks: fileassoc; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\{#MyProgId}"; ValueType: string; ValueName: "FriendlyTypeName"; ValueData: "{#MyAppName} 文書"; Tasks: fileassoc; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\{#MyProgId}\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\{#MyAppExeName},0"; Tasks: fileassoc; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\{#MyProgId}\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: fileassoc; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\.pdf\OpenWithProgids"; ValueType: string; ValueName: "{#MyProgId}"; ValueData: ""; Tasks: fileassoc; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\.doc\OpenWithProgids"; ValueType: string; ValueName: "{#MyProgId}"; ValueData: ""; Tasks: fileassoc; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\.docx\OpenWithProgids"; ValueType: string; ValueName: "{#MyProgId}"; ValueData: ""; Tasks: fileassoc; Flags: uninsdeletevalue

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent
; アプリ内の更新は /SILENT /RELAUNCH=1 でウィザードを出さずに実行するため、完了後にアプリを起動し直す
Filename: "{app}\{#MyAppExeName}"; Flags: nowait; Check: ShouldRelaunch

[Code]
// インストール後にアプリを起動し直すかどうかを返す
// アプリ内の更新が付ける /RELAUNCH=1 のときだけ起動する (手作業のサイレントインストールでは起動しない)
function ShouldRelaunch: Boolean;
begin
  Result := WizardSilent and (ExpandConstant('{param:RELAUNCH|0}') = '1');
end;
