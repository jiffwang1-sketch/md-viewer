param(
    [Parameter(Mandatory=$true)][string]$Exe,
    [Parameter(Mandatory=$true)][string]$Target,
    [Parameter(Mandatory=$true)][string]$OutDir,
    [int]$Frames = 20,
    [int]$IntervalMs = 80
)

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

if (Test-Path $OutDir) { Remove-Item $OutDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

$bounds = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
$bmp = New-Object System.Drawing.Bitmap $bounds.Width, $bounds.Height
$g = [System.Drawing.Graphics]::FromImage($bmp)
$size = New-Object System.Drawing.Size($bounds.Width, $bounds.Height)

function Shot([string]$path) {
    $g.CopyFromScreen($bounds.X, $bounds.Y, 0, 0, $size)
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
}

$proc = Start-Process -FilePath $Exe -ArgumentList "`"$Target`"" -PassThru

$sw = [System.Diagnostics.Stopwatch]::StartNew()
while ($sw.ElapsedMilliseconds -lt 5000) {
    $proc.Refresh()
    if ($proc.MainWindowHandle -ne [IntPtr]::Zero) { break }
    Start-Sleep -Milliseconds 50
}
Write-Host ("window at " + $sw.ElapsedMilliseconds + "ms")

Start-Sleep -Milliseconds 1500
Shot "$OutDir\before.png"

$shell = New-Object -ComObject WScript.Shell
[void]$shell.AppActivate($proc.Id)
Start-Sleep -Milliseconds 400

$sw2 = [System.Diagnostics.Stopwatch]::StartNew()
[System.Windows.Forms.SendKeys]::SendWait("{F5}")

for ($i = 0; $i -lt $Frames; $i++) {
    $t = $sw2.ElapsedMilliseconds
    Shot ("{0}\f{1:d2}-{2}ms.png" -f $OutDir, $i, $t)
    $remain = $IntervalMs - ($sw2.ElapsedMilliseconds - $t)
    if ($remain -gt 0) { Start-Sleep -Milliseconds $remain }
}
Write-Host ("frames done at " + $sw2.ElapsedMilliseconds + "ms")
Write-Host ("pid=" + $proc.Id)

Stop-Process -Id $proc.Id -Force
$g.Dispose()
$bmp.Dispose()
