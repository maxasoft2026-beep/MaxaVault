Тук стоят ffmpeg.exe и ffprobe.exe (вграденият ffmpeg на MaxaVault, LGPL).
Откъде: https://github.com/BtbN/FFmpeg-Builds/releases → най-новата стабилна „ffmpeg-n<версия>-latest-win64-lgpl-<версия>.zip“
(НЕ „gpl“ и НЕ „shared“). От архива: bin\ffmpeg.exe и bin\ffprobe.exe → тук; LICENSE.txt → ..\licenses\FFmpeg-LICENSE.txt.
После: tools\pin-ffmpeg.ps1 (проверява LGPL и закрепва контролните суми), dotnet build.
