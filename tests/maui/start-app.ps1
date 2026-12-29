# Starts the published desktop app and fails if it exits, or shows no window, within the time given.
param(
    [Parameter(Mandatory)] [string] $Exe,
    [Parameter(Mandatory)] [string] $Screenshot,
    [int] $Seconds = 20
)
$ErrorActionPreference = 'Stop'

$started = Get-Date
$app = Start-Process -FilePath (Resolve-Path $Exe) -PassThru
Start-Sleep -Seconds $Seconds
$app.Refresh()

try {
    Add-Type -AssemblyName System.Windows.Forms, System.Drawing
    $bounds = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $image = New-Object System.Drawing.Bitmap $bounds.Width, $bounds.Height
    [System.Drawing.Graphics]::FromImage($image).CopyFromScreen($bounds.Location, [System.Drawing.Point]::Empty, $bounds.Size)
    $image.Save((Join-Path (Get-Location) $Screenshot))
} catch {
    Write-Warning "No screenshot: $_"
}

if ($app.HasExited) {
    Get-WinEvent -FilterHashtable @{ LogName = 'Application'; Level = 2; StartTime = $started } -ErrorAction SilentlyContinue |
        Select-Object -First 3 | ForEach-Object { Write-Host $_.Message }
    throw "The app exited with code $($app.ExitCode)."
}

$window = $app.MainWindowHandle
Stop-Process -Id $app.Id
if ($window -eq 0) { throw 'The app is running but shows no window.' }
Write-Host 'The app started and shows a window.'
