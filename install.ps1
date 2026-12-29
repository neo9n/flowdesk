# Installs FlowDesk for the current user. No admin rights needed.
#   irm https://raw.githubusercontent.com/neo9n/flowdesk/main/install.ps1 | iex
& {
    $ErrorActionPreference = 'Stop'
    $ProgressPreference = 'SilentlyContinue' # the progress bar makes downloads much slower in Windows PowerShell
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12

    $url = 'https://github.com/neo9n/flowdesk/releases/latest/download/FlowDeskApp-win-Setup.exe'
    if ($env:FLOWDESK_SETUP_URL) { $url = $env:FLOWDESK_SETUP_URL } # for testing
    $setup = Join-Path ([IO.Path]::GetTempPath()) "FlowDesk-Setup-$([guid]::NewGuid().ToString('N')).exe"
    try {
        Write-Host 'Downloading FlowDesk'
        Invoke-WebRequest $url -OutFile $setup -UseBasicParsing
        Write-Host 'Installing'
        $run = Start-Process $setup '--silent' -PassThru
        $null = $run.Handle # keeps the exit code readable
        $run.WaitForExit()
        if ($run.ExitCode -ne 0) { throw "The installer stopped with code $($run.ExitCode)." }
        Write-Host 'FlowDesk is installed. Open it from the Start menu.' -ForegroundColor Green
    }
    catch { Write-Host "FlowDesk wasn't installed. $($_.Exception.Message)" -ForegroundColor Red }
    finally { Remove-Item $setup -ErrorAction SilentlyContinue }
}
