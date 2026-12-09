$ErrorActionPreference = 'Stop'
$launcherRoot = Split-Path $PSScriptRoot -Parent
$assetDir = Join-Path $launcherRoot 'renderer/assets'
$iconPath = Join-Path $assetDir 'atrium.ico'
$electronDir = Join-Path $launcherRoot 'node_modules/electron/dist'
$exePath = Join-Path $electronDir 'Atrium.exe'

# ICO conversion preserves the approved artwork, with native Windows icon sizes.
Add-Type -AssemblyName System.Drawing
$source = [Drawing.Image]::FromFile((Join-Path $assetDir 'atrium-icon.png'))
$sizes = @(16, 24, 32, 48, 64, 128, 256)
$images = @()
try {
  foreach ($size in $sizes) {
    $bitmap = New-Object Drawing.Bitmap($size, $size)
    $graphics = [Drawing.Graphics]::FromImage($bitmap)
    $stream = New-Object IO.MemoryStream
    try {
      $graphics.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
      $graphics.DrawImage($source, 0, 0, $size, $size)
      $bitmap.Save($stream, [Drawing.Imaging.ImageFormat]::Png)
      $images += ,$stream.ToArray()
    } finally { $graphics.Dispose(); $bitmap.Dispose(); $stream.Dispose() }
  }
} finally { $source.Dispose() }
$file = [IO.File]::Create($iconPath)
$writer = New-Object IO.BinaryWriter($file)
try {
  $writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$sizes.Count)
  $offset = 6 + 16 * $sizes.Count
  for ($i = 0; $i -lt $sizes.Count; $i++) {
    $dimension = if ($sizes[$i] -eq 256) { 0 } else { $sizes[$i] }
    $writer.Write([byte]$dimension); $writer.Write([byte]$dimension)
    $writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]32)
    $writer.Write([uint32]$images[$i].Length); $writer.Write([uint32]$offset)
    $offset += $images[$i].Length
  }
  foreach ($bytes in $images) { $writer.Write([byte[]]$bytes) }
} finally { $writer.Dispose(); $file.Dispose() }

# Keep Electron's original binary intact; brand a sibling using Windows resources.
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class AtriumResources {
  [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
  public static extern IntPtr BeginUpdateResource(string file, bool deleteExisting);
  [DllImport("kernel32.dll", SetLastError=true)]
  public static extern bool UpdateResource(IntPtr handle, IntPtr type, IntPtr name, ushort language, byte[] data, uint size);
  [DllImport("kernel32.dll", SetLastError=true)]
  public static extern bool EndUpdateResource(IntPtr handle, bool discard);
}
'@
Copy-Item -LiteralPath (Join-Path $electronDir 'electron.exe') -Destination $exePath -Force
$handle = [AtriumResources]::BeginUpdateResource($exePath, $false)
if ($handle -eq [IntPtr]::Zero) { throw 'Could not open Atrium.exe resources.' }
$committed = $false
try {
  $groupStream = New-Object IO.MemoryStream
  $group = New-Object IO.BinaryWriter($groupStream)
  $group.Write([uint16]0); $group.Write([uint16]1); $group.Write([uint16]$sizes.Count)
  for ($i = 0; $i -lt $sizes.Count; $i++) {
    $id = 200 + $i
    $bytes = [byte[]]$images[$i]
    if (![AtriumResources]::UpdateResource($handle, [IntPtr]3, [IntPtr]$id, 1033, $bytes, $bytes.Length)) { throw 'Could not write icon resource.' }
    $dimension = if ($sizes[$i] -eq 256) { 0 } else { $sizes[$i] }
    $group.Write([byte]$dimension); $group.Write([byte]$dimension); $group.Write([uint16]0)
    $group.Write([uint16]1); $group.Write([uint16]32); $group.Write([uint32]$bytes.Length); $group.Write([uint16]$id)
  }
  $group.Flush()
  $bytes = $groupStream.ToArray()
  # Electron's primary application icon group is resource 1.
  if (![AtriumResources]::UpdateResource($handle, [IntPtr]14, [IntPtr]1, 1033, $bytes, $bytes.Length)) { throw 'Could not write icon group.' }
  $group.Dispose(); $groupStream.Dispose()
  if (![AtriumResources]::EndUpdateResource($handle, $false)) { throw 'Could not save executable resources.' }
  $committed = $true
} finally { if (!$committed) { [void][AtriumResources]::EndUpdateResource($handle, $true) } }

$shell = New-Object -ComObject WScript.Shell
foreach ($folder in @([Environment]::GetFolderPath('Desktop'), [Environment]::GetFolderPath('Programs'))) {
  $shortcut = $shell.CreateShortcut((Join-Path $folder 'Atrium.lnk'))
  $shortcut.TargetPath = $exePath
  $shortcut.Arguments = '"' + $launcherRoot + '"'
  $shortcut.WorkingDirectory = $launcherRoot
  $shortcut.IconLocation = $iconPath + ',0'
  $shortcut.Description = 'Atrium — every app in one place'
  $shortcut.Save()
}
Write-Output "Created $exePath and Atrium shortcuts on the desktop and Start menu."
