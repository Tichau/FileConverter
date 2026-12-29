# Functions shared by the tests of the installer. Meant for a CI machine: without Use-TestDataFolder, they overwrite the user settings.
$ErrorActionPreference = 'Stop'

$dataFolder = if ($env:FILECONVERTER_DATA_FOLDER) { $env:FILECONVERTER_DATA_FOLDER } else { "$env:LOCALAPPDATA\FileConverter" }

# Keep the settings and the logs of the tests in their own folder.
function Use-TestDataFolder {
    $env:FILECONVERTER_DATA_FOLDER = $script:dataFolder = "$env:RUNNER_TEMP\data"
}

function Preset($name, $type, $extension, $action, $settings) {
    $xml = ($settings.GetEnumerator() | ForEach-Object { "<Settings Key=`"$($_.Key)`" Value=`"$($_.Value)`" />" }) -join ''
    "<ConversionPreset Name=`"$name`" OutputType=`"$type`"><InputTypes>$extension</InputTypes><InputPostConversionAction>$action</InputPostConversionAction>$xml<OutputFileNameTemplate>(p)(f)</OutputFileNameTemplate></ConversionPreset>"
}

function Set-UserSettings($simultaneousConversions, $presets) {
    New-Item -ItemType Directory $dataFolder -Force | Out-Null
    Set-Content "$dataFolder\Settings.user.xml" "<?xml version=`"1.0`" encoding=`"utf-8`"?><Settings SerializationVersion=`"4`"><MaximumNumberOfSimultaneousConversions>$simultaneousConversions</MaximumNumberOfSimultaneousConversions>$($presets -join '')<ExitApplicationWhenConversionsFinished>true</ExitApplicationWhenConversionsFinished><DurationBetweenEndOfConversionsAndApplicationExit>0</DurationBetweenEndOfConversionsAndApplicationExit><CheckUpgradeAtStartup>false</CheckUpgradeAtStartup></Settings>"
}

# Download the installer of the build job of this run and return its path. The tests start at the same time as the build and call this
# function once they are prepared, rather than waiting for the end of the build to start.
function Wait-Installer {
    if ($env:FILECONVERTER_INSTALLER) { return $env:FILECONVERTER_INSTALLER }
    $run = "repos/$env:GITHUB_REPOSITORY/actions/runs/$env:GITHUB_RUN_ID"
    $deadline = (Get-Date).AddMinutes(15)
    for ($i = 0; -not $artifact; $i++) {
        if ((Get-Date) -gt $deadline) { throw 'The installer has not been built in time.' }
        if ($i) { Start-Sleep 3 }
        # Less often than the artifact: the number of requests per hour is limited.
        if (-not $build -or $i % 5 -eq 0) { $build = gh api "$run/jobs" --jq '.jobs[] | select(.name == "build")' | ConvertFrom-Json }
        if (-not $build) { continue }
        if ($build.conclusion -and $build.conclusion -ne 'success') { throw "There is no installer to test, the build ended with: $($build.conclusion)." }
        # When the whole run is started again, the installer of the previous attempt is there until the new one replaces it.
        $artifact = gh api "$run/artifacts?name=FileConverter-setup-unsigned" --jq '.artifacts' | ConvertFrom-Json |
            Where-Object { $build.conclusion -eq 'success' -or $_.created_at -ge $build.started_at } | Sort-Object id | Select-Object -Last 1
    }

    $folder = (New-Item -ItemType Directory "$env:RUNNER_TEMP\installer").FullName
    gh api "repos/$env:GITHUB_REPOSITORY/actions/artifacts/$($artifact.id)/zip" > "$folder.zip"
    if ($LASTEXITCODE -ne 0) { throw 'Can not download the installer.' }
    & "$env:WINDIR\System32\tar.exe" -xf "$folder.zip" -C $folder
    if ($LASTEXITCODE -ne 0) { throw 'Can not extract the installer.' }
    # The release is only published when every test ran with the same installer.
    "artifact-id=$($artifact.id)" >> $env:GITHUB_OUTPUT
    Write-Host "The installer is ready (artifact $($artifact.id))."
    (Get-Item "$folder\*.msi").FullName
}

# Extract the files of an installer without installing it, and return their folder.
function Expand-Installer($msi) {
    Start-Process msiexec -ArgumentList "/a `"$msi`" /qn TARGETDIR=`"$env:RUNNER_TEMP\install`"" -Wait
    $folder = (Get-ChildItem "$env:RUNNER_TEMP\install" -Recurse -Filter FileConverter.exe).DirectoryName
    if (-not $folder) { throw 'FileConverter.exe is not in the installer.' }
    $folder
}

function Get-PublishedInstaller($url, $hash) {
    $path = "$env:RUNNER_TEMP\$(Split-Path $url -Leaf)"
    Invoke-WebRequest $url -OutFile $path -MaximumRetryCount 5 -RetryIntervalSec 10
    if ((Get-FileHash $path).Hash -ne $hash) { throw "Unexpected installer: $url" }
    $path
}
function Get-Version22 { Get-PublishedInstaller 'https://github.com/Tichau/FileConverter/releases/download/v2.2/FileConverter-2.2-x64-setup.msi' '78bb9755b35a94e59a72f299b6b63b5da472deb5c2b03ce016e5fe9f116a3554' }

$installFolder = "$env:ProgramFiles\File Converter"

function Install($msi, [switch]$AllowSkippedFiles) {
    $log = "$msi.log"
    $process = Start-Process msiexec -ArgumentList "/i `"$msi`" /qn /norestart /l*v `"$log`"" -Wait -PassThru
    $skipped = @(Select-String -Path $log -Pattern 'Disallowing installation')
    if ($skipped -and -not $AllowSkippedFiles) { throw "The installer skips some files: $($skipped[0].Line)" }
    if ($process.ExitCode -notin 0, 3010) { Get-Content $log -Tail 80; throw "The installation of $msi failed: $($process.ExitCode)." }
    Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*' | Where-Object { $_.PSObject.Properties['DisplayName'] -and $_.DisplayName -eq 'File Converter' }
}

function Get-Hashes($root) { Get-ChildItem $root -Recurse -File | ForEach-Object { "$($_.FullName.Substring($root.Length)) $((Get-FileHash $_.FullName).Hash)" } }
function Test-InstalledFiles($extracted) {
    $differences = Compare-Object @(Get-Hashes $extracted) @(Get-Hashes $installFolder)
    if ($differences) { $differences | Format-Table -AutoSize | Out-Host; throw 'The installed files are not the ones of the installer after the upgrade.' }
}