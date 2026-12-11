# Прави иконата и логото на MaxaVault от дизайна на MaxaBlock (icon.svg, viewBox 88):
# тъмносин квадрат със заоблени ъгли (#0F2A4A), зелен щит (#22C55E), бяло „M“.
# Резултат: src\MaxaVault.App\Assets\maxavault.ico (16–256 px) и logo.png (256 px).
# Пуска се с Windows PowerShell (ползва вградения WPF – нищо не се инсталира).
param([string]$OutDir = (Join-Path $PSScriptRoot "..\src\MaxaVault.App\Assets"))
Add-Type -AssemblyName PresentationCore, WindowsBase
New-Item -ItemType Directory -Force $OutDir | Out-Null

function Render([int]$size) {
  $dv = New-Object System.Windows.Media.DrawingVisual
  $dc = $dv.RenderOpen()
  $s = $size / 88.0
  $dc.PushTransform((New-Object System.Windows.Media.ScaleTransform($s, $s)))
  $bg = New-Object System.Windows.Media.SolidColorBrush ([System.Windows.Media.Color]::FromRgb(0x0F, 0x2A, 0x4A))
  $dc.DrawRoundedRectangle($bg, $null, (New-Object System.Windows.Rect(0, 0, 88, 88)), 20, 20)
  $green = New-Object System.Windows.Media.SolidColorBrush ([System.Windows.Media.Color]::FromRgb(0x22, 0xC5, 0x5E))
  $shield = [System.Windows.Media.Geometry]::Parse("M44,14 L72,24 L72,46 C72,62 58,72 44,78 C30,72 16,62 16,46 L16,24 Z")
  $dc.DrawGeometry($green, $null, $shield)
  $pen = New-Object System.Windows.Media.Pen ([System.Windows.Media.Brushes]::White), 5
  $pen.StartLineCap = 'Round'; $pen.EndLineCap = 'Round'; $pen.LineJoin = 'Round'
  $m = [System.Windows.Media.Geometry]::Parse("M32,56 L32,34 L44,48 L56,34 L56,56")
  $dc.DrawGeometry($null, $pen, $m)
  $dc.Pop(); $dc.Close()
  $rtb = New-Object System.Windows.Media.Imaging.RenderTargetBitmap($size, $size, 96, 96, [System.Windows.Media.PixelFormats]::Pbgra32)
  $rtb.Render($dv)
  $enc = New-Object System.Windows.Media.Imaging.PngBitmapEncoder
  $enc.Frames.Add([System.Windows.Media.Imaging.BitmapFrame]::Create($rtb))
  $ms = New-Object System.IO.MemoryStream
  $enc.Save($ms)
  return ,$ms.ToArray()
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$pngs = @{}
foreach ($sz in $sizes) { $pngs[$sz] = Render $sz }
[IO.File]::WriteAllBytes((Join-Path $OutDir "logo.png"), $pngs[256])

# ICO с PNG вътре (поддържа се от Windows Vista нататък).
$ms = New-Object System.IO.MemoryStream
$bw = New-Object System.IO.BinaryWriter($ms)
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
foreach ($sz in $sizes) {
  $d = $pngs[$sz]
  $bw.Write([byte]($(if ($sz -ge 256) { 0 } else { $sz }))); $bw.Write([byte]($(if ($sz -ge 256) { 0 } else { $sz })))
  $bw.Write([byte]0); $bw.Write([byte]0); $bw.Write([uint16]1); $bw.Write([uint16]32)
  $bw.Write([uint32]$d.Length); $bw.Write([uint32]$offset)
  $offset += $d.Length
}
foreach ($sz in $sizes) { $bw.Write($pngs[$sz]) }
$bw.Flush()
[IO.File]::WriteAllBytes((Join-Path $OutDir "maxavault.ico"), $ms.ToArray())
"Готово: " + (Get-ChildItem $OutDir | ForEach-Object { "$($_.Name) ($($_.Length) байта)" }) -join ', '
