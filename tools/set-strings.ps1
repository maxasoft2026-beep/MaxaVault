# Записва текстове в .resx: set-strings.ps1 -Resx <файл.resx> -Json <файл.json>
# JSON: { "Ключ": "текст", ... }; стойност null = ключът се маха. Ако .resx го няма – прави се от Strings.resx
# (английския) като шаблон, с празен списък от текстове. Пише UTF-8 с BOM.
param([Parameter(Mandatory)] [string]$Resx, [Parameter(Mandatory)] [string]$Json, [switch]$FromTemplate)
$ErrorActionPreference = 'Stop'
$template = Join-Path $PSScriptRoot '..\src\MaxaVault.App\Resources\Strings.resx'
$doc = New-Object System.Xml.XmlDocument
$doc.PreserveWhitespace = $false
if (Test-Path -LiteralPath $Resx) { $doc.Load((Resolve-Path -LiteralPath $Resx).Path) }
else {
  $doc.Load((Resolve-Path $template).Path)
  foreach ($d in @($doc.root.SelectNodes('data'))) { [void]$doc.root.RemoveChild($d) }
}
$map = Get-Content -LiteralPath $Json -Raw -Encoding UTF8 | ConvertFrom-Json
$set = 0; $add = 0; $del = 0
foreach ($p in $map.PSObject.Properties) {
  $node = $doc.root.SelectSingleNode("data[@name='$($p.Name)']")
  if ($null -eq $p.Value) { if ($node) { [void]$doc.root.RemoveChild($node); $del++ }; continue }
  if ($node) { $node.SelectSingleNode('value').InnerText = [string]$p.Value; $set++ }
  else {
    $n = $doc.CreateElement('data'); $n.SetAttribute('name', $p.Name)
    $a = $doc.CreateAttribute('xml', 'space', 'http://www.w3.org/XML/1998/namespace'); $a.Value = 'preserve'; [void]$n.Attributes.Append($a)
    $v = $doc.CreateElement('value'); $v.InnerText = [string]$p.Value; [void]$n.AppendChild($v)
    [void]$doc.root.AppendChild($n); $add++
  }
}
$ws = New-Object System.Xml.XmlWriterSettings
$ws.Indent = $true; $ws.Encoding = New-Object System.Text.UTF8Encoding $true
$full = [IO.Path]::GetFullPath($Resx)
$w = [System.Xml.XmlWriter]::Create($full, $ws); $doc.Save($w); $w.Dispose()
"{0}: сменени {1}, добавени {2}, махнати {3}" -f (Split-Path $Resx -Leaf), $set, $add, $del
