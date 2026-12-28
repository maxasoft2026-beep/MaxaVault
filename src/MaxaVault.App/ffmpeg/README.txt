Тук стоят ffmpeg.exe и ffprobe.exe (вграденият ffmpeg на MaxaVault, LGPL).
Откъде: https://github.com/BtbN/FFmpeg-Builds/releases → изданието „autobuild“ от ПОСЛЕДНИЯ ден на месец (другите се трият след 14 дни), „ffmpeg-n<версия>-…-win64-lgpl-<версия>.zip“
(НЕ „gpl“ и НЕ „shared“). От архива: bin\ffmpeg.exe и bin\ffprobe.exe → тук; LICENSE.txt → ..\licenses\FFmpeg-LICENSE.txt.
После: tools\pin-ffmpeg.ps1 (проверява LGPL и закрепва контролните суми), dotnet build.
