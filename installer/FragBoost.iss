; Instalador do FragBoost (Inno Setup 6). Gerado pelo build\Build-Installer.ps1, que passa:
;   /DAppVersion=x.y.z   /DPublishDir=<pasta do dotnet publish>   /DOutputDir=<pasta de saída>
;   /DSIGN + /Sfragboost=<comando do signtool>  (só quando há certificado de assinatura)

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef PublishDir
  #define PublishDir "..\artifacts\publish"
#endif
#ifndef OutputDir
  #define OutputDir "..\artifacts"
#endif

[Setup]
AppId={{6F1C2B9E-4D7A-4C1E-9B53-2A8E0F7D4C61}
AppName=FragBoost
AppVersion={#AppVersion}
AppVerName=FragBoost {#AppVersion}
AppPublisher=FragBoost
VersionInfoVersion={#AppVersion}
VersionInfoDescription=Instalador do FragBoost
DefaultDirName={autopf}\FragBoost
DefaultGroupName=FragBoost
DisableProgramGroupPage=yes
; O app roda como administrador (manifesto requireAdministrator); a instalação também.
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Windows 10 22H2 (build 19045) ou mais novo
MinVersion=10.0.19045
OutputDir={#OutputDir}
OutputBaseFilename=FragBoost-Setup-{#AppVersion}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
UninstallDisplayIcon={app}\FragBoost.exe
UninstallDisplayName=FragBoost
CloseApplications=yes
RestartApplications=no
#ifdef SIGN
SignTool=fragboost
SignedUninstaller=yes
#endif

[Languages]
Name: "ptbr"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"

[Tasks]
Name: "desktopicon"; Description: "Criar atalho na área de trabalho"; GroupDescription: "Atalhos:"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\FragBoost"; Filename: "{app}\FragBoost.exe"; Comment: "Otimizador do Windows para CS2"
Name: "{autodesktop}\FragBoost"; Filename: "{app}\FragBoost.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\FragBoost.exe"; Description: "Abrir o FragBoost"; Flags: nowait postinstall skipifsilent

[UninstallRun]
; Apaga a tarefa "Iniciar com o Windows", se o usuário tiver ligado.
Filename: "{sys}\schtasks.exe"; Parameters: "/Delete /TN FragBoost /F"; Flags: runhidden; RunOnceId: "ApagarTarefaFragBoost"

[Code]
function InitializeUninstall(): Boolean;
begin
  Result := True;
  if not UninstallSilent() then
    Result := MsgBox(
      'Antes de desinstalar, recomendamos abrir o FragBoost e usar Backups > Desfazer tudo, ' +
      'para voltar o Windows e o CS2 às configurações de antes do app.' + #13#10#13#10 +
      'A desinstalação remove o programa, mas não desfaz os ajustes aplicados. ' +
      'Seus dados (histórico, backups e gravações) ficam em %AppData%\FragBoost.' + #13#10#13#10 +
      'Continuar a desinstalação agora?',
      mbConfirmation, MB_YESNO) = IDYES;
end;
