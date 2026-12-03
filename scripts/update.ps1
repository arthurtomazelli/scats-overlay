<#
.SYNOPSIS
    Gets the latest version, rebuilds and (re)starts the widget. Run it again any time: with
    nothing new it only makes sure the widget is running. The settings button closes the widget
    itself; run by hand, closing a running elevated widget takes one UAC prompt.
#>
$ErrorActionPreference = 'Stop'
$TaskName = 'Overlay Hardware Widget'
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$project = Join-Path $repo 'src\Overlay'
$output = Join-Path $project 'bin\Release\net8.0-windows'
$exe = Join-Path $output 'Overlay.exe'
$stamp = Join-Path $output 'built-commit.txt'
$closing = Join-Path $output 'closing-for-update.txt' # left by the settings button as it quits

function Start-Widget {
    if (Get-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue) { Start-ScheduledTask -TaskName $TaskName }
    elseif (Test-Path $exe) { Start-Process $exe -WorkingDirectory $output }
}

try {
    # Kept next to the build, so a failed update from the button can be read afterwards.
    Start-Transcript -Path (Join-Path $output 'update.log') -Force | Out-Null

    if (Test-Path $closing) {
        Remove-Item $closing
        # Poll instead of Wait-Process: this script is not elevated and the widget is, and Wait-Process
        # can't open it, so it returned at once and the script then raced the widget's shutdown.
        $deadline = (Get-Date).AddSeconds(20)
        while ((Get-Process Overlay -ErrorAction SilentlyContinue) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 300 }
    }

    Write-Host 'Getting the latest version...'
    git -C $repo pull --ff-only
    if ($LASTEXITCODE -ne 0) { Write-Warning 'Could not update from git; building what is here.' }

    $commit = git -C $repo rev-parse HEAD
    $changed = git -C $repo status --porcelain
    $running = Get-Process Overlay -ErrorAction SilentlyContinue
    if (-not $changed -and (Test-Path $stamp) -and (Get-Content $stamp) -eq $commit) {
        if (-not $running) { Start-Widget }
        Write-Host 'Already up to date.'
        Start-Sleep -Seconds 2
        return
    }

    if ($running) {
        Write-Host 'Closing the widget (accept the admin prompt)...'
        Start-Process powershell.exe -Verb RunAs -Wait -WindowStyle Hidden -ArgumentList '-NoProfile', '-Command',
            'Get-Process Overlay -ErrorAction SilentlyContinue | Stop-Process -Force'
        if (Get-Process Overlay -ErrorAction SilentlyContinue) { throw 'The widget is still running.' }
    }

    Write-Host 'Building...'
    dotnet build $project -c Release --nologo -v quiet
    if ($LASTEXITCODE -ne 0) {
        Start-Widget # the previous build is still there
        throw 'The build failed (see above). The previous version was started again.'
    }
    Set-Content -Path $stamp -Value $commit

    Start-Widget
    Write-Host 'Updated and running.'
    Start-Sleep -Seconds 2
}
catch {
    Write-Host $_ -ForegroundColor Red
    if (-not (Get-Process Overlay -ErrorAction SilentlyContinue)) { Start-Widget }
    Read-Host 'Press Enter to close'
    exit 1
}
