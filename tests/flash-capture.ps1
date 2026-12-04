param(
    [Parameter(Mandatory=$true)][string]$Exe,
    [Parameter(Mandatory=$true)][string]$Target,
    [Parameter(Mandatory=$true)][string]$OutDir,
    [int]$Frames = 18,
    [int]$IntervalMs = 80,
    [int]$CropW = 0,
    [int]$CropH = 0
)

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

if (Test-Path $OutDir) { Remove-Item $OutDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

$bounds = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
$shotW = $bounds.Width
$shotH = $bounds.Height
if ($CropW -gt 0 -and $CropH -gt 0) {
    # Center of screen
    $shotW = [Math]::Min($CropW, $bounds.Width)
    $shotH = [Math]::Min($CropH, $bounds.Height)
}
$srcX = $bounds.X + [int](($bounds.Width - $shotW) / 2)
$srcY = $bounds.Y + [int](($bounds.Height - $shotH) / 2)
$srcPoint = New-Object System.Drawing.Point($srcX, $srcY)
$size = New-Object System.Drawing.Size($shotW, $shotH)

# Pre-create the bitmap/graphics to reduce per-frame overhead
$bmp = New-Object System.Drawing.Bitmap $shotW, $shotH
$g = [System.Drawing.Graphics]::FromImage($bmp)

$proc = Start-Process -FilePath $Exe -ArgumentList "`"$Target`"" -PassThru
$sw = [System.Diagnostics.Stopwatch]::StartNew()

$times = @()
for ($i = 0; $i -lt $Frames; $i++) {
    $t = $sw.ElapsedMilliseconds
    $g.CopyFromScreen($srcPoint, [System.Drawing.Point]::Empty, $size)
    $path = Join-Path $OutDir ("f{0:D2}-{1:D4}ms.png" -f $i, $t)
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $times += "$i=$t"
    $next = ($i + 1) * $IntervalMs
    $wait = $next - $sw.ElapsedMilliseconds
    if ($wait -gt 0) { Start-Sleep -Milliseconds $wait }
}
$sw.Stop()

$g.Dispose()
$bmp.Dispose()

Write-Host ("captured {0} frames in {1}ms" -f $Frames, $sw.ElapsedMilliseconds)
Write-Host ("times: " + ($times -join " "))
Write-Host ("pid: " + $proc.Id)
