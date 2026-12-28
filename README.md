# MaxaVault

**MaxaVault** is a free Windows program for encrypted containers, built as a simple interface on top of the **VeraCrypt** engine. The cryptography is VeraCrypt's and is not modified.

*Български — по-долу.*

## Features
- Encrypted containers mounted as a drive letter; password or password + key file; PIM 1415 by default.
- Container types: regular file, hidden container inside (plausible deniability), disguised file, whole USB stick (optionally with a small unencrypted partition holding the portable version), film container (an .mp4 that plays normally and opens as a container with MaxaVault and the password).
- **Near-zero traces**: removes the container's traces from the registry (MountedDevices, MountPoints2), shellbags, Prefetch, search index, Office "Recent", Jump Lists and Explorer; thumbnail caching is off while a container is open.
- **Panic button**: saves open files, closes the containers and the programs using them, clears temp files and Office caches.
- Office autosave inside the container instead of AutoRecover; secure password screen; clipboard protection; password strength estimate (zxcvbn).
- Recovery key on paper (optional); password change without re-encrypting the data.
- 21 languages, light and dark theme, installer and portable version.
- No telemetry, no logs, remembers nothing you type. The only automatic internet connection is the check for a new version (once a day, can be turned off; sends only the program name and version). Updates are installed only with a valid MaxaSoft signature and never while a container is open.

Honest limits: against a forensic examiner traces are *almost* zero (pagefile, SSD, antivirus/OneDrive can keep data). Against malware with administrator rights no program can protect you.

## Download
Signed installer and portable version: [Releases](../../releases).

## Build
Requirements: Windows 10/11 x64, .NET SDK 10, Inno Setup 6. FFmpeg is not in the repository — see `src/MaxaVault.App/ffmpeg/README.txt`.

```powershell
dotnet test tests\MaxaVault.Tests --filter "Category!=Admin"
powershell -ExecutionPolicy Bypass -File tools\build-release.ps1        # unsigned
powershell -ExecutionPolicy Bypass -File tools\build-release.ps1 -Sign  # signed (maintainer only)
```

## Licenses
- MaxaVault's own code: **MIT** — see [LICENSE](LICENSE).
- Third-party components keep their own licenses (see `src/MaxaVault.App/licenses/`):
  - VeraCrypt driver `veracrypt.sys` — Apache License 2.0 / TrueCrypt License 3.0 (IDRIX). MaxaVault is not affiliated with or endorsed by the VeraCrypt or TrueCrypt projects.
  - FFmpeg (downloaded on demand, LGPL build) — LGPL.
  - zxcvbn — MIT.

Security issues: see [SECURITY.md](SECURITY.md).

Published by **MaxaSoft** · author Ognyan Zdravkov.

---

## Български
**MaxaVault** е безплатна програма за Windows за криптирани контейнери – прост интерфейс върху двигателя на VeraCrypt (криптографията не е променяна). Нулеви следи от контейнера, паник бутон, скрит контейнер, контейнер в цяла флашка и във филм, 21 езика. Без телеметрия, без логове. Сама се свързва с интернет само за да провери за нова версия (веднъж на ден, може да се изключи; изпраща само името и версията си). Готовите файлове (подписани) са в [Releases](../../releases).
