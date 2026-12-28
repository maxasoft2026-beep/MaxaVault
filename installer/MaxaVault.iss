; Инсталатор на MaxaVault (Inno Setup 6). Прави се с tools\build-release.ps1.
; Слага програмата (с вграден .NET) и – ако на компютъра няма VeraCrypt – драйвера veracrypt.sys
; (подписан от Microsoft) като системна услуга. Деинсталаторът маха драйвера само ако е сложен от MaxaVault.

#ifndef AppVer
  #define AppVer "1.0.0"
#endif
#define Src "..\publish\MaxaVault"

[Setup]
AppId={{60A16756-153F-4753-9827-6D7D321795B9}
AppName=MaxaVault
AppVersion={#AppVer}
AppVerName=MaxaVault {#AppVer}
AppPublisher=MaxaSoft
AppPublisherURL=https://maxasoft.app/
AppCopyright=© 2026 MaxaSoft
VersionInfoVersion={#AppVer}
DefaultDirName={autopf}\MaxaVault
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
OutputDir=..\release
OutputBaseFilename=MaxaVault_Setup_{#AppVer}
SetupIconFile=..\src\MaxaVault.App\Assets\maxavault.ico
UninstallDisplayIcon={app}\MaxaVault.exe
UninstallDisplayName=MaxaVault
LicenseFile=..\src\MaxaVault.App\licenses\VeraCrypt-License.txt
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
; Програмата не трябва да работи по време на инсталиране/деинсталиране.
AppMutex=Local\MaxaVault.App
CloseApplications=no

; Английски – пръв и по подразбиране (общото правило); инсталаторът не следва езика на Windows.
; Избраният тук език се записва в {app}\language.txt и програмата го взема при първото пускане.
ShowLanguageDialog=yes
LanguageDetectionMethod=none
#ifdef Sign
; Подпис Certum Open Source (tools\sign.ps1) – и за деинсталатора. Само с build-release.ps1 -Sign.
SignTool=mvsign
SignedUninstaller=yes
#endif

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "bg"; MessagesFile: "compiler:Languages\Bulgarian.isl"
Name: "de"; MessagesFile: "compiler:Languages\German.isl"
Name: "fr"; MessagesFile: "compiler:Languages\French.isl"
Name: "es"; MessagesFile: "compiler:Languages\Spanish.isl"
Name: "it"; MessagesFile: "compiler:Languages\Italian.isl"
Name: "pt"; MessagesFile: "compiler:Languages\Portuguese.isl"
Name: "pl"; MessagesFile: "compiler:Languages\Polish.isl"

[CustomMessages]
en.DesktopIcon=Desktop icon
bg.DesktopIcon=Икона на работния плот
de.DesktopIcon=Desktop-Symbol
fr.DesktopIcon=Icône sur le bureau
es.DesktopIcon=Icono en el escritorio
it.DesktopIcon=Icona sul desktop
pt.DesktopIcon=Ícone no ambiente de trabalho
pl.DesktopIcon=Ikona na pulpicie
en.DriverStatus=Installing the encryption driver...
bg.DriverStatus=Слагане на драйвера за криптиране...
de.DriverStatus=Verschlüsselungstreiber wird installiert...
fr.DriverStatus=Installation du pilote de chiffrement...
es.DriverStatus=Instalando el controlador de cifrado...
it.DriverStatus=Installazione del driver di crittografia...
pt.DriverStatus=A instalar o controlador de encriptação...
pl.DriverStatus=Instalowanie sterownika szyfrowania...
en.DriverFailed=The encryption driver could not be installed (code %1). MaxaVault will try to load it when started.
bg.DriverFailed=Драйверът за криптиране не можа да се сложи (код %1). MaxaVault ще опита да го зареди при пускане.
de.DriverFailed=Der Verschlüsselungstreiber konnte nicht installiert werden (Code %1). MaxaVault versucht, ihn beim Start zu laden.
fr.DriverFailed=Le pilote de chiffrement n'a pas pu être installé (code %1). MaxaVault essaiera de le charger au démarrage.
es.DriverFailed=No se pudo instalar el controlador de cifrado (código %1). MaxaVault intentará cargarlo al iniciarse.
it.DriverFailed=Impossibile installare il driver di crittografia (codice %1). MaxaVault proverà a caricarlo all'avvio.
pt.DriverFailed=Não foi possível instalar o controlador de encriptação (código %1). O MaxaVault tentará carregá-lo ao iniciar.
pl.DriverFailed=Nie udało się zainstalować sterownika szyfrowania (kod %1). MaxaVault spróbuje go załadować przy uruchomieniu.
en.LaunchApp=Start MaxaVault
bg.LaunchApp=Пусни MaxaVault
de.LaunchApp=MaxaVault starten
fr.LaunchApp=Lancer MaxaVault
es.LaunchApp=Iniciar MaxaVault
it.LaunchApp=Avvia MaxaVault
pt.LaunchApp=Iniciar o MaxaVault
pl.LaunchApp=Uruchom MaxaVault

en.ContainersOpen=Close the open containers in MaxaVault first, then uninstall again.
bg.ContainersOpen=Първо затворете отворените контейнери в MaxaVault и после деинсталирайте отново.
de.ContainersOpen=Schließen Sie zuerst die geöffneten Container in MaxaVault und deinstallieren Sie dann erneut.
fr.ContainersOpen=Fermez d'abord les conteneurs ouverts dans MaxaVault, puis relancez la désinstallation.
es.ContainersOpen=Cierre primero los contenedores abiertos en MaxaVault y vuelva a desinstalar.
it.ContainersOpen=Chiudere prima i contenitori aperti in MaxaVault, poi disinstallare di nuovo.
pt.ContainersOpen=Feche primeiro os contentores abertos no MaxaVault e volte a desinstalar.
pl.ContainersOpen=Najpierw zamknij otwarte kontenery w MaxaVault, a następnie odinstaluj ponownie.

[Tasks]
Name: "desktopicon"; Description: "{cm:DesktopIcon}"; Flags: unchecked

[Files]
Source: "{#Src}\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion

[Icons]
Name: "{autoprograms}\MaxaVault"; Filename: "{app}\MaxaVault.exe"
Name: "{autodesktop}\MaxaVault"; Filename: "{app}\MaxaVault.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\MaxaVault.exe"; Description: "{cm:LaunchApp}"; Flags: postinstall nowait skipifsilent unchecked shellexec

[UninstallDelete]
Type: files; Name: "{app}\language.txt"
; Свалените обновления и бележката за последната проверка.
Type: filesandordirs; Name: "{app}\update"
; ffmpeg, изтеглен от програмата (v1.3.0+), не е от инсталатора – маха се изрично.
Type: filesandordirs; Name: "{app}\ffmpeg"

[UninstallRun]
Filename: "{app}\MaxaVault.exe"; Parameters: "--uninstall-driver"; Flags: runhidden waituntilterminated; RunOnceId: "UninstallDriver"

[Code]
procedure CurStepChanged(CurStep: TSetupStep);
var
  R: Integer;
begin
  if CurStep = ssPostInstall then
  begin
    // Езикът на инсталатора – за първото пускане на програмата. Тихото обновяване не го сменя.
    if not (WizardSilent and FileExists(ExpandConstant('{app}\language.txt'))) then
      SaveStringToFile(ExpandConstant('{app}\language.txt'), ExpandConstant('{language}'), False);
    WizardForm.StatusLabel.Caption := CustomMessage('DriverStatus');
    if not Exec(ExpandConstant('{app}\MaxaVault.exe'), '--install-driver', '', SW_HIDE, ewWaitUntilTerminated, R) then
      R := -1;
    if R <> 0 then
      SuppressibleMsgBox(FmtMessage(CustomMessage('DriverFailed'), [IntToStr(R)]), mbError, MB_OK, IDOK);
  end;
end;

// Преди проверката дали програмата работи (AppMutex): тя се затваря сама. При отворен контейнер махането спира.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  R: Integer;
begin
  if CurUninstallStep <> usAppMutexCheck then Exit;
  if not Exec(ExpandConstant('{app}\MaxaVault.exe'), '--krai', '', SW_HIDE, ewWaitUntilTerminated, R) then Exit;
  if R = 4 then
  begin
    SuppressibleMsgBox(CustomMessage('ContainersOpen'), mbError, MB_OK, IDOK);
    Abort;
  end;
end;
