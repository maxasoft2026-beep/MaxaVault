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

; Предлага езика на Windows; ако не е сред 21-те – първия, английския.
; Избраният тук език се записва в {app}\language.txt и програмата го взема при първото пускане.
ShowLanguageDialog=yes
LanguageDetectionMethod=uilanguage
; Логото на MaxaSoft горе вдясно в прозорците на инсталатора.
WizardSmallImageFile=maxasoft-logo-128.png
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
Name: "pt_BR"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"
Name: "nl"; MessagesFile: "compiler:Languages\Dutch.isl"
Name: "pl"; MessagesFile: "compiler:Languages\Polish.isl"
Name: "cs"; MessagesFile: "compiler:Languages\Czech.isl"
Name: "hu"; MessagesFile: "compiler:Languages\Hungarian.isl"
Name: "ro"; MessagesFile: "lang\ro.isl"
Name: "ru"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "el"; MessagesFile: "lang\el.isl"
Name: "tr"; MessagesFile: "compiler:Languages\Turkish.isl"
Name: "sv"; MessagesFile: "compiler:Languages\Swedish.isl"
Name: "ja"; MessagesFile: "compiler:Languages\Japanese.isl"
Name: "ko"; MessagesFile: "compiler:Languages\Korean.isl"
Name: "zh_CN"; MessagesFile: "lang\zh_CN.isl"
Name: "id"; MessagesFile: "lang\id.isl"

[CustomMessages]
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

en.ContainersOpen=Close the open containers in MaxaVault first, then uninstall again.
bg.ContainersOpen=Първо затворете отворените контейнери в MaxaVault и после деинсталирайте отново.
de.ContainersOpen=Schließen Sie zuerst die geöffneten Container in MaxaVault und deinstallieren Sie dann erneut.
fr.ContainersOpen=Fermez d'abord les conteneurs ouverts dans MaxaVault, puis relancez la désinstallation.
es.ContainersOpen=Cierre primero los contenedores abiertos en MaxaVault y vuelva a desinstalar.
it.ContainersOpen=Chiudere prima i contenitori aperti in MaxaVault, poi disinstallare di nuovo.
pt.ContainersOpen=Feche primeiro os contentores abertos no MaxaVault e volte a desinstalar.
pl.ContainersOpen=Najpierw zamknij otwarte kontenery w MaxaVault, a następnie odinstaluj ponownie.
pt_BR.DriverStatus=Instalando o driver de criptografia...
nl.DriverStatus=Het versleutelingsstuurprogramma wordt geïnstalleerd...
cs.DriverStatus=Instaluje se šifrovací ovladač...
hu.DriverStatus=A titkosító illesztőprogram telepítése...
ro.DriverStatus=Se instalează driverul de criptare...
ru.DriverStatus=Установка драйвера шифрования...
el.DriverStatus=Εγκατάσταση του προγράμματος οδήγησης κρυπτογράφησης...
tr.DriverStatus=Şifreleme sürücüsü yükleniyor...
sv.DriverStatus=Krypteringsdrivrutinen installeras...
ja.DriverStatus=暗号化ドライバーをインストールしています...
ko.DriverStatus=암호화 드라이버를 설치하는 중...
zh_CN.DriverStatus=正在安装加密驱动程序...
id.DriverStatus=Memasang driver enkripsi...
pt_BR.DriverFailed=Não foi possível instalar o driver de criptografia (código %1). O MaxaVault tentará carregá-lo ao iniciar.
nl.DriverFailed=Het versleutelingsstuurprogramma kon niet worden geïnstalleerd (code %1). MaxaVault probeert het bij het starten te laden.
cs.DriverFailed=Šifrovací ovladač se nepodařilo nainstalovat (kód %1). MaxaVault se ho pokusí načíst při spuštění.
hu.DriverFailed=A titkosító illesztőprogramot nem sikerült telepíteni (kód: %1). A MaxaVault indításkor megpróbálja betölteni.
ro.DriverFailed=Driverul de criptare nu a putut fi instalat (cod %1). MaxaVault va încerca să îl încarce la pornire.
ru.DriverFailed=Не удалось установить драйвер шифрования (код %1). MaxaVault попробует загрузить его при запуске.
el.DriverFailed=Δεν ήταν δυνατή η εγκατάσταση του προγράμματος οδήγησης κρυπτογράφησης (κωδικός %1). Το MaxaVault θα προσπαθήσει να το φορτώσει κατά την εκκίνηση.
tr.DriverFailed=Şifreleme sürücüsü yüklenemedi (kod %1). MaxaVault başlatıldığında yüklemeyi deneyecek.
sv.DriverFailed=Krypteringsdrivrutinen kunde inte installeras (kod %1). MaxaVault försöker läsa in den vid start.
ja.DriverFailed=暗号化ドライバーをインストールできませんでした (コード %1)。MaxaVault の起動時に読み込みを試みます。
ko.DriverFailed=암호화 드라이버를 설치할 수 없습니다(코드 %1). MaxaVault가 시작할 때 불러오기를 시도합니다.
zh_CN.DriverFailed=无法安装加密驱动程序(代码 %1)。MaxaVault 启动时会尝试加载它。
id.DriverFailed=Driver enkripsi tidak dapat dipasang (kode %1). MaxaVault akan mencoba memuatnya saat dijalankan.
pt_BR.ContainersOpen=Feche primeiro os contêineres abertos no MaxaVault e desinstale novamente.
nl.ContainersOpen=Sluit eerst de geopende containers in MaxaVault en verwijder het programma daarna opnieuw.
cs.ContainersOpen=Nejprve zavřete otevřené kontejnery v programu MaxaVault a potom odinstalaci spusťte znovu.
hu.ContainersOpen=Először zárja be a megnyitott tárolókat a MaxaVaultban, majd indítsa újra az eltávolítást.
ro.ContainersOpen=Închideți mai întâi containerele deschise în MaxaVault, apoi dezinstalați din nou.
ru.ContainersOpen=Сначала закройте открытые контейнеры в MaxaVault, затем повторите удаление.
el.ContainersOpen=Κλείστε πρώτα τα ανοιχτά κοντέινερ στο MaxaVault και μετά κάντε ξανά απεγκατάσταση.
tr.ContainersOpen=Önce MaxaVault'taki açık kapsayıcıları kapatın, ardından yeniden kaldırın.
sv.ContainersOpen=Stäng först de öppna behållarna i MaxaVault och avinstallera sedan igen.
ja.ContainersOpen=先に MaxaVault で開いているコンテナを閉じてから、もう一度アンインストールしてください。
ko.ContainersOpen=먼저 MaxaVault에서 열려 있는 컨테이너를 닫은 다음 다시 제거하세요.
zh_CN.ContainersOpen=请先在 MaxaVault 中关闭已打开的容器,然后重新卸载。
id.ContainersOpen=Tutup dahulu kontainer yang terbuka di MaxaVault, lalu hapus instalasi lagi.

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[Files]
Source: "{#Src}\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion

[Icons]
Name: "{autoprograms}\MaxaVault"; Filename: "{app}\MaxaVault.exe"
Name: "{autodesktop}\MaxaVault"; Filename: "{app}\MaxaVault.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\MaxaVault.exe"; Description: "{cm:LaunchProgram,MaxaVault}"; Flags: postinstall nowait skipifsilent unchecked shellexec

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
  L: String;
begin
  if CurStep = ssPostInstall then
  begin
    // Езикът на инсталатора – за първото пускане на програмата. Тихото обновяване не го сменя.
    if not (WizardSilent and FileExists(ExpandConstant('{app}\language.txt'))) then
    begin
      L := ActiveLanguage;
      StringChangeEx(L, '_', '-', True);
      SaveStringToFile(ExpandConstant('{app}\language.txt'), AnsiString(L), False);
    end;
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
