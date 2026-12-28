# Run real conversions with the files of the installer. Meant for a CI machine: it overwrites the user settings.
. "$PSScriptRoot/common.ps1"
$middleware = (Resolve-Path 'Middleware').Path

$dir = (New-Item -ItemType Directory "$env:RUNNER_TEMP\smoke").FullName

# Every output format, with the file to convert.
$formats = [ordered]@{
    Aac = 'sound.mp3'; Flac = 'sound.mp3'; Mp3 = 'short.mp4'; Ogg = 'sound.mp3'
    Avi = 'short.mp4'; Mkv = 'short.mp4'; Mp4 = 'movie.mkv'; Ogv = 'short.mp4'; Webm = 'short.mp4'; Gif = 'short.mp4'
    Avif = 'image.png'; Ico = 'image.png'; Jpg = 'image.png'; Webp = 'image.png'; Pdf = 'image.png'
    Png = 'document.pdf'
}

Set-UserSettings 1 @(
    # Encode in real time, with enough progress reports to fill the pipe where ffmpeg writes them.
    Preset 'Long' 'Mkv' 'mp4' 'None' @{ EnableFFMPEGCustomCommand = 'True'; FFMPEGCustomCommand = '-vf realtime -preset ultrafast -stats_period 0.1' }
    Preset 'Wav8' 'Wav' 'mp3' 'None' @{ AudioEncodingMode = 'Wav8' }
    Preset 'Fail' 'Mp4' 'mp4' 'Delete' @{ EnableFFMPEGCustomCommand = 'True'; FFMPEGCustomCommand = '-c:v doesnotexist' }
    Preset 'Delete' 'Mp3' 'wav' 'Delete' @{}
    Preset 'DeleteSame' 'Mp4' 'mp4' 'Delete' @{}
    Preset 'VideoToMkv' 'Mkv' 'mov' 'None' @{}
    Preset 'VideoToMp4' 'Mp4' 'mov' 'None' @{}
    Preset 'LowQuality' 'Mp4' 'mkv' 'None' @{ VideoQuality = '20' }
    Preset 'Quarter' 'Webp' 'jpg' 'None' @{ ImageScale = '0.25'; ImageQuality = '80' }
    Preset 'Dpi' 'Jpg' 'pdf' 'None' @{ DocumentDpi = '300' }
    Preset 'DpiTooHigh' 'Jpg' 'pdf' 'None' @{ DocumentDpi = '3000' }
    Preset 'DpiScale' 'Jpg' 'pdf' 'None' @{ DocumentDpi = '300'; ImageScale = '0.5' }
    Preset 'Archive' 'Gif' 'mp4' 'MoveInArchiveFolder' @{}
    foreach ($type in $formats.Keys) { Preset "To$type" $type $formats[$type].Split('.')[1] 'None' @{} }
)

& "$middleware\ffmpeg\ffmpeg.exe" -v error -f lavfi -i testsrc=d=15:r=10 -pix_fmt yuv420p "$dir\long.mp4"
& "$middleware\ffmpeg\ffmpeg.exe" -v error -f lavfi -i sine=d=2 "$dir\sound.mp3"
Copy-Item "$dir\long.mp4" "$dir\keep.mp4"
& "$middleware\ffmpeg\ffmpeg.exe" -v error -f lavfi -i testsrc=d=1:r=10 -f lavfi -i sine=d=1 -pix_fmt yuv420p "$dir\short.mp4"
Copy-Item "$dir\short.mp4" "$dir\archive.mp4"
& "$middleware\ffmpeg\ffmpeg.exe" -v error -i "$dir\short.mp4" "$dir\movie.mkv"
& "$middleware\ffmpeg\ffmpeg.exe" -v error -f lavfi -i testsrc=d=1 -frames:v 1 "$dir\image.png"
Set-Content "$dir\damaged.pdf" 'not a pdf'
Copy-Item "$dir\movie.mkv" "$dir\encoded.mkv"
& "$middleware\ffmpeg\ffmpeg.exe" -v error -f lavfi -i testsrc=s=1002x701 -frames:v 1 "$dir\photo.jpg"
# Videos that would be wrong if they were only copied: trimmed, with a part cut in the middle, without presentation time, rotated.
& "$middleware\ffmpeg\ffmpeg.exe" -v error -f lavfi -i testsrc=d=11:r=30 -pix_fmt yuv420p "$dir\source.mov"
& "$middleware\ffmpeg\ffmpeg.exe" -v error -ss 5.5 -i "$dir\source.mov" -c copy "$dir\trimmed.mov"
python .github/scripts/cut-video.py "$dir\source.mov" "$dir\cut.mov" 5 5.1
if ($LASTEXITCODE -ne 0) { throw 'Can not cut the video.' }
# Only the video track is trimmed: the duration of the file is still the one of the sound.
& "$middleware\ffmpeg\ffmpeg.exe" -v error -i "$dir\source.mov" -f lavfi -i sine=d=11 -c:v copy -c:a aac "$dir\with-sound.mov"
python .github/scripts/cut-video.py "$dir\with-sound.mov" "$dir\trimmed-track.mov" 4 11
if ($LASTEXITCODE -ne 0) { throw 'Can not trim the video.' }
& "$middleware\ffmpeg\ffmpeg.exe" -v error -i "$dir\source.mov" -c copy -bsf:v h264_mp4toannexb "$dir\unordered.avi"
& "$middleware\ffmpeg\ffmpeg.exe" -v error -display_rotation 90 -i "$dir\source.mov" -c copy "$dir\rotated.mov"
# A video whose end is missing.
& "$middleware\ffmpeg\ffmpeg.exe" -v error -i "$dir\long.mp4" -c copy "$dir\truncated.mkv"
$bytes = [IO.File]::ReadAllBytes("$dir\truncated.mkv")
[IO.File]::WriteAllBytes("$dir\truncated.mkv", $bytes[0..[int]($bytes.Length * 0.6)])
Copy-Item "$dir\long.mp4" "$dir\closed.mp4"
Copy-Item "$dir\short.mp4" "$dir\locked.mp4"
foreach ($file in 'same.wav', 'same.flac', 'readonly.wav') { & "$middleware\ffmpeg\ffmpeg.exe" -v error -i "$dir\sound.mp3" "$dir\$file" }
Set-ItemProperty "$dir\readonly.wav" IsReadOnly $true
# A minimal document with two pages.
Set-Content "$dir\document.pdf" @'
%PDF-1.4
1 0 obj << /Type /Catalog /Pages 2 0 R >> endobj
2 0 obj << /Type /Pages /Kids [3 0 R 4 0 R] /Count 2 >> endobj
3 0 obj << /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] >> endobj
4 0 obj << /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] >> endobj
trailer << /Root 1 0 R >>
%%EOF
'@

# Many pages, converted in parallel: each page is wider than the previous one to check their order.
Set-Content "$dir\pages.ps" '1 1 22 { << /PageSize [ 4 -1 roll 10 mul 100 add 100 ] >> setpagedevice 0 0 50 50 rectfill showpage } for'
& "$middleware\gs\gswin64c.exe" -q -sDEVICE=pdfwrite -o "$dir\pages é.pdf" "$dir\pages.ps"

# Extract the installer rather than using the build output, to detect the files it misses.
$msi = Wait-Installer
$bin = Expand-Installer $msi

function Get-Languages($folder) { Get-ChildItem "$folder\Languages" -Recurse -File | ForEach-Object { $_.FullName.Substring($folder.Length) } }
$languages = @(Get-Content "$(Split-Path $msi)\languages.txt")
if ($languages.Count -eq 0) { throw 'No language has been built.' }
if (Compare-Object $languages @(Get-Languages $bin)) { throw 'The languages of the installer are not the ones of the build.' }
"$($languages.Count) language files are in the installer."
$exe = "$bin\FileConverter.exe"

# Office is not available on CI machines: only check that the interop dlls can be loaded with all their dependencies.
$loadTypes = "`$ErrorActionPreference = 'Stop'; foreach (`$name in 'NetOffice', 'WordApi', 'ExcelApi', 'PowerPointApi') { `$count = [Reflection.Assembly]::LoadFrom('$bin\' + `$name + '.dll').GetTypes().Count; `$name + ': ' + `$count + ' types loaded' }"
powershell.exe -NoProfile -Command $loadTypes
if ($LASTEXITCODE -ne 0) { throw 'The Office interop dlls can not be loaded.' }

New-Item 'HKCU:\Software\FileConverter' -Force | Set-ItemProperty -Name Path -Value $exe

# Check the limits of simultaneous conversions. The output is read at the end of the script.
Copy-Item $bin "$env:RUNNER_TEMP\queue" -Recurse
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$netstandard = (Get-ChildItem "$env:WINDIR\Microsoft.NET\assembly\GAC_MSIL\netstandard" -Recurse -Filter netstandard.dll | Select-Object -First 1).FullName
$wpf = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\WPF"
& $csc -nologo -platform:x64 "-lib:$wpf" "-r:$exe" "-r:$bin\CommunityToolkit.Mvvm.dll" "-r:$netstandard" -r:System.Xaml.dll -r:WindowsBase.dll -r:PresentationCore.dll -r:PresentationFramework.dll "-out:$env:RUNNER_TEMP\queue\queue-test.exe" (Resolve-Path .github/scripts/queue-test.cs).Path
if ($LASTEXITCODE -ne 0) { throw 'Can not compile the test of the queue.' }
Copy-Item "$exe.config" "$env:RUNNER_TEMP\queue\queue-test.exe.config"
$queueFiles = (New-Item -ItemType Directory "$env:RUNNER_TEMP\queue-files").FullName
# They mostly wait, so run them at the same time.
$queues = foreach ($test in 0..2) { Start-Process "$env:RUNNER_TEMP\queue\queue-test.exe" -ArgumentList "`"$queueFiles`" $test" -RedirectStandardOutput "$env:RUNNER_TEMP\queue$test.txt" -PassThru }
$null = $queues.Handle # Needed to get the exit codes.

# Replace Ghostscript by an application that never ends, to check that a bad document doesn't block the other files.
$stuckBin = "$env:RUNNER_TEMP\stuck"
Copy-Item $bin $stuckBin -Recurse
Set-Content "$env:RUNNER_TEMP\stuck.cs" 'class Program { static void Main() { System.Threading.Thread.Sleep(-1); } }'
Remove-Item "$stuckBin\gswin64c.exe"
& $csc -nologo "-out:$stuckBin\gswin64c.exe" "$env:RUNNER_TEMP\stuck.cs"
if ($LASTEXITCODE -ne 0) { throw 'Can not compile the replacement of Ghostscript.' }
# Only wait 5s for Ghostscript in this copy, instead of 60s: replace the constant (PdfPageCountTimeout) in the compiled code.
$latin1 = [Text.Encoding]::Latin1
$code = $latin1.GetString([IO.File]::ReadAllBytes("$stuckBin\FileConverter.exe"))
$timeout = $latin1.GetString([byte[]](0x20, 0x60, 0xEA, 0, 0)) # ldc.i4 60000
if ($code.Split($timeout).Count -ne 2) { throw 'The timeout of Ghostscript should be exactly once in FileConverter.exe.' }
[IO.File]::WriteAllBytes("$stuckBin\FileConverter.exe", $latin1.GetBytes($code.Replace($timeout, $latin1.GetString([byte[]](0x20, 0x88, 0x13, 0, 0)))))

function Convert-File($preset, $file) {
    $files = ($file | ForEach-Object { "`"$dir\$_`"" }) -join ' '
    Start-Process $exe -ArgumentList "--conversion-preset `"$preset`" $files" -PassThru
}

Copy-Item "$dir\document.pdf" "$dir\stuck.pdf"
Copy-Item "$dir\image.png" "$dir\after.png"
$stuck = Start-Process "$stuckBin\FileConverter.exe" -ArgumentList "--conversion-preset `"ToWebp`" `"$dir\stuck.pdf`" `"$dir\after.png`"" -PassThru
$long = Convert-File 'Long' 'long.mp4'
$wav = Convert-File 'Wav8' 'sound.mp3'
$fail = Convert-File 'Fail' 'keep.mp4'
$archive = Convert-File 'Archive' 'archive.mp4'
$damaged = Convert-File 'ToPng' 'damaged.pdf'
$same = Convert-File 'Delete' 'same.wav', 'same.flac'
$readonly = Convert-File 'Delete' 'readonly.wav'
$lock = [IO.File]::Open("$dir\locked.mp4", 'Open', 'Read', 'Read')
$locked = Convert-File 'DeleteSame' 'locked.mp4'
$closed = Convert-File 'Long' 'closed.mp4'
$encoded = Convert-File 'LowQuality' 'encoded.mkv'
$truncated = Convert-File 'ToMp4' 'truncated.mkv'
$videos = @(
    @{ Process = Convert-File 'VideoToMkv' 'trimmed.mov'; Output = 'trimmed.mkv'; Frames = 165 }
    @{ Process = Convert-File 'VideoToMp4' 'trimmed.mov'; Output = 'trimmed.mp4'; Frames = 165; Complete = $true }
    @{ Process = Convert-File 'VideoToMp4' 'trimmed-track.mov'; Output = 'trimmed-track.mp4'; Frames = 120 }
    @{ Process = Convert-File 'VideoToMp4' 'with-sound.mov'; Output = 'with-sound.mp4'; Frames = 330; Copied = $true }
    @{ Process = Convert-File 'VideoToMp4' 'cut.mov'; Output = 'cut.mp4'; Frames = 327 }
    @{ Process = Convert-File 'VideoToMp4' 'unordered.avi'; Output = 'unordered.mp4'; Frames = 330 }
    @{ Process = Convert-File 'VideoToMkv' 'rotated.mov'; Output = 'rotated.mkv'; Frames = 330; Size = '240x320' }
    @{ Process = Convert-File 'VideoToMp4' 'source.mov'; Output = 'source.mp4'; Frames = 330; Copied = $true }
)
$photo = Convert-File 'Quarter' 'photo.jpg'
Copy-Item "$dir\document.pdf" "$dir\dpi.pdf"
Copy-Item "$dir\document.pdf" "$dir\dpi-scale.pdf"
Copy-Item "$dir\document.pdf" "$dir\dpi-high.pdf"
$dpiTooHigh = Convert-File 'DpiTooHigh' 'dpi-high.pdf'
$dpi = Convert-File 'Dpi' 'dpi.pdf'
$dpiScale = Convert-File 'DpiScale' 'dpi-scale.pdf'
$manyPages = Convert-File 'ToPng' 'pages é.pdf'
$jobs = foreach ($type in $formats.Keys) { @{ Type = $type; Process = Convert-File "To$type" $formats[$type] } }

$errors = @()
$watch = [Diagnostics.Stopwatch]::StartNew()
function Show-Step($name) { Write-Host ('{0,5:n1}s {1}' -f $watch.Elapsed.TotalSeconds, $name) }
# Close the window during the conversion.
for ($i = 0; $i -lt 60 -and -not ((Test-Path "$dir\closed.mkv") -and $closed.MainWindowHandle -ne 0); $i++) { Start-Sleep -Milliseconds 250; $closed.Refresh() }
if (-not $closed.CloseMainWindow()) { $errors += 'The window can not be closed.' }

# The application exits by itself only when the conversion succeeds.
if (-not $wav.WaitForExit(30000)) { $errors += '8-bit wav conversion failed.' }
if (-not $long.WaitForExit(60000)) { $errors += 'Long conversion failed or is stuck.' }
foreach ($job in $jobs) {
    if (-not $job.Process.WaitForExit(30000)) { $errors += "Conversion to $($job.Type) failed." }
    elseif ($job.Process.ExitCode -ne 0) { $errors += "Conversion to $($job.Type) crashed." }
}
foreach ($process in $encoded, $truncated, $photo, $dpi, $dpiScale, $dpiTooHigh + $videos.Process) { if (-not $process.WaitForExit(60000)) { $errors += "This conversion failed: $($process.StartInfo.Arguments)" } }
Show-Step 'small conversions'
if (-not $manyPages.WaitForExit(60000)) { $errors += 'Conversion of a document with many pages failed.' }
if (-not $archive.WaitForExit(10000)) { $errors += 'Conversion to gif with archive failed or is stuck.' }
if (-not (Get-ChildItem $dir -Recurse -Filter archive.mp4 | Where-Object DirectoryName -ne $dir)) { $errors += 'archive.mp4 was not archived.' }
if (-not $closed.WaitForExit(60000)) { $errors += 'The application is still running after its window has been closed.' }
elseif ($closed.ExitCode -ne 0) { $errors += 'The application crashed after its window has been closed.' }
Show-Step 'long conversions'
$duration = & "$bin\ffmpeg.exe" -i "$dir\closed.mkv" -c copy -f null - 2>&1 | Out-String
if ($duration -notmatch 'Duration: 00:00:15') { $errors += 'The conversion has not been finished after closing the window.' }
if (-not $same.WaitForExit(30000)) { $errors += 'Conversion of files with the same name failed.' }
if (-not $readonly.WaitForExit(30000)) { $errors += 'The conversion is stuck when the input file is read-only.' }
Show-Step 'same names'
for ($i = 0; $i -lt 90 -and -not (Test-Path "$dir\after.webp"); $i++) { Start-Sleep 1 }
if (-not (Test-Path "$dir\after.webp")) { $errors += 'A document that blocks Ghostscript blocks the other files too.' }
if ($stuck.HasExited) { $errors += 'The application crashed when Ghostscript is stuck.' }
if (Get-Process gswin64c -ErrorAction SilentlyContinue | Where-Object Path -like "$stuckBin*") { $errors += 'Ghostscript is still running after the timeout.' }
Show-Step 'stuck'
foreach ($queue in $queues) {
    if (-not $queue.WaitForExit(60000)) { $queue | Stop-Process -Force; $errors += 'The test of the queue is stuck.' }
    elseif ($queue.ExitCode -ne 0) { $errors += 'The limits of simultaneous conversions are wrong.' }
}
Get-Content "$env:RUNNER_TEMP\queue?.txt" | Select-String 'Queue with|Expected|Exception' | Out-Host
if ($locked.HasExited) { $errors += 'The application crashed with a locked file.' }
if ($damaged.HasExited) { $errors += 'The application crashed with a damaged document.' }
if ($fail.HasExited) { $errors += 'The conversion that should fail did not.' }
Show-Step 'queue'
$long, $wav, $fail, $archive, $damaged, $same, $readonly, $locked, $closed, $manyPages, $encoded, $truncated, $photo, $dpi, $dpiScale, $dpiTooHigh, $stuck + $videos.Process + $jobs.Process | Where-Object { -not $_.HasExited } |
    Stop-Process -Force -PassThru | ForEach-Object { $_.WaitForExit() } # Their logs can only be read once they are closed.
Get-Process ffmpeg -ErrorAction SilentlyContinue | Stop-Process -Force
$lock.Close()

# Check that these jobs really ran and failed, the application could also be frozen.
foreach ($job in @{ Name = 'fail'; Process = $fail }, @{ Name = 'damaged'; Process = $damaged }, @{ Name = 'locked'; Process = $locked }, @{ Name = 'stuck'; Process = $stuck }) {
    $logs = Get-ChildItem "$env:LOCALAPPDATA\FileConverter\Diagnostics-*-$($job.Process.Id)" | Get-ChildItem -Filter *.log
    if (-not ($logs | Select-String -SimpleMatch 'Conversion Failed.' -List)) { $errors += "The '$($job.Name)' job has not reported its failure." }
}

$sameFiles = (Get-ChildItem $dir -Filter 'same*' | Sort-Object Name).Name -join ', '
if ($sameFiles -ne 'same (2).mp3, same.mp3') { $errors += "Expected two mp3 for the files with the same name but found: $sameFiles." }

$lockedFiles = (Get-ChildItem $dir -Filter 'locked*').Name -join ', '
if ($lockedFiles -ne 'locked.mp4') { $errors += "Expected only locked.mp4 but found: $lockedFiles." }

foreach ($output in 'encoded.mp4', 'truncated.mp4', 'photo.webp', 'readonly.wav', 'readonly.mp3', 'long.mkv', 'sound.wav', 'archive.gif', 'sound.aac', 'sound.flac', 'short.mp3', 'sound.ogg', 'short.avi', 'short.mkv',
    'movie.mp4', 'short.ogv', 'short.webm', 'short.gif', 'image.avif', 'image.ico', 'image.jpg', 'image.webp', 'image.pdf') {
    if (-not (Test-Path "$dir\$output")) { $errors += "$output is missing." }
}

$pages = @(Get-ChildItem $dir -Filter 'document*.png').Count
if ($pages -ne 2) { $errors += "Expected 2 images for document.pdf but found $pages." }

# The video is only encoded when it is needed.
$copied = 'The video has been copied without re-encoding'
$expectedLogs = @(
    @{ Process = $stuck; Text = "Ghostscript can't count the pages"; Found = $true }
    foreach ($video in $videos) { @{ Process = $video.Process; Text = $copied; Found = [bool]$video.Copied } }
    foreach ($job in $jobs | Where-Object Type -in 'Mp4', 'Mkv') { @{ Process = $job.Process; Text = $copied; Found = $job.Type -eq 'Mp4' } }
    @{ Process = $encoded; Text = $copied; Found = $false }
    @{ Process = $truncated; Text = 'Fail to copy the streams, encode them instead'; Found = $true }
)
foreach ($expected in $expectedLogs) {
    $logs = Get-ChildItem "$env:LOCALAPPDATA\FileConverter\Diagnostics-*-$($expected.Process.Id)" | Get-ChildItem -Filter *.log
    if (-not $logs) { $errors += 'A log is missing.' }
    if ([bool]($logs | Select-String -SimpleMatch $expected.Text -List) -ne $expected.Found) { $errors += "'$($expected.Text)' in the log should be $($expected.Found)." }
}
foreach ($video in $videos) {
    # Compare the presentation times too: they go backwards when they are wrong.
    $info = & "$bin\ffmpeg.exe" -hide_banner -i "$dir\$($video.Output)" -vf showinfo -fps_mode passthrough -f null - 2>&1 | Out-String
    $times = @([regex]::Matches($info, 'pts_time:\s*([\d.]+)') | ForEach-Object { [double]$_.Groups[1].Value })
    $ordered = -not (1..($times.Count - 1) | Where-Object { $times[$_] -le $times[$_ - 1] })
    if ([Math]::Abs($times.Count - $video.Frames) -gt 3 -or -not $ordered) { $errors += "$($video.Output) has $($times.Count) frames instead of $($video.Frames) (ordered: $ordered)." }
    if ($video.Complete) {
        # The removed part should not be in the file, even hidden.
        $content = & "$bin\ffmpeg.exe" -hide_banner -ignore_editlist 1 -i "$dir\$($video.Output)" -f null - 2>&1 | Out-String
        if ($content -notmatch 'Duration: 00:00:05') { $errors += "$($video.Output) still contains the removed part of the video." }
    }
    if ($video.Size -and $info -notmatch $video.Size) { $errors += "$($video.Output) has not the expected size ($($video.Size))." }
}

$photoInfo = & "$bin\ffmpeg.exe" -i "$dir\photo.webp" -f null - 2>&1 | Out-String
if ($photoInfo -notmatch '251x175') { $errors += 'The scaled photo has not the expected size (251x175).' }

# The pages are 200 points wide: 833 pixels at 300 DPI, and half of it with a scale of 50%. The maximum is 600 DPI.
foreach ($expected in @{ File = 'dpi (2).jpg'; Size = '833x833' }, @{ File = 'dpi-high (2).jpg'; Size = '166[67]x166[67]' }, @{ File = 'dpi-scale (2).jpg'; Size = '41[67]x41[67]' }) {
    $info = & "$bin\ffmpeg.exe" -hide_banner -i "$dir\$($expected.File)" -f null - 2>&1 | Out-String
    if ($info -notmatch ", $($expected.Size)\b") { $errors += "$($expected.File) has not the expected size ($($expected.Size)): $info" }
}

$widths = foreach ($page in 1..22) {
    $image = if ($page -eq 1) { "$dir\pages é.png" } else { "$dir\pages é ($page).png" }
    if (Test-Path $image) { $header = [IO.File]::ReadAllBytes($image); $header[18] * 256 + $header[19] } else { 0 }
}
$expectedWidths = 1..22 | ForEach-Object { ($_ * 10 + 100) * 200 / 72 }
for ($i = 0; $i -lt 22; $i++) { if ([Math]::Abs($widths[$i] - $expectedWidths[$i]) -gt 1) { $errors += "Page $($i + 1) is missing or misplaced (width: $($widths[$i]))." } }
$logs = Get-ChildItem "$env:LOCALAPPDATA\FileConverter\Diagnostics-*-$($manyPages.Id)" | Get-ChildItem -Filter *.log
if ($logs | Select-String -SimpleMatch 'render the document instead') { $errors += 'The page count can not be read without rendering the document.' }

$kept = (Get-ChildItem $dir -Filter 'keep*').Name -join ', '
if ($kept -ne 'keep.mp4') { $errors += "After a failure, expected only keep.mp4 but found: $kept." }

# The logs of an instance open for more than a day can't be deleted: it should not prevent the next conversions.
$open = Start-Process $exe -ArgumentList '--settings' -PassThru
for ($i = 0; $i -lt 60 -and $open.MainWindowHandle -eq 0; $i++) { Start-Sleep -Milliseconds 250; $open.Refresh() }
$openLogs = @(Get-ChildItem "$env:LOCALAPPDATA\FileConverter" -Directory -Filter "Diagnostics-*-$($open.Id)")
if ($open.HasExited -or $openLogs.Count -ne 1) { $errors += 'The instance to keep open has not started.' }
$openLogs | ForEach-Object { $_.CreationTime = (Get-Date).AddDays(-2) }
Copy-Item "$dir\image.png" "$dir\other-open.png"
$otherOpen = Convert-File 'ToWebp' 'other-open.png'
$null = $otherOpen.Handle # Needed to get the exit code.
if (-not $otherOpen.WaitForExit(30000)) { $errors += 'The conversion is stuck when another instance is open for more than a day.'; $otherOpen | Stop-Process -Force }
elseif ($otherOpen.ExitCode -ne 0 -or -not (Test-Path "$dir\other-open.webp")) { $errors += 'The conversion failed when another instance is open for more than a day.' }
if (-not $open.HasExited) { $open | Stop-Process -Force; $open.WaitForExit() }

Show-Step 'checks'
try { & "$PSScriptRoot/settings-test.ps1" $exe } catch { $errors += "The test of the settings failed: $_" }
Show-Step 'settings'
Get-ChildItem $dir -File | Format-Table Name, Length
if ($errors) {
    "Exit codes: long $($long.ExitCode), wav $($wav.ExitCode), fail $($fail.ExitCode)"
    Get-ChildItem "$env:LOCALAPPDATA\FileConverter" -Recurse -Filter *.log | ForEach-Object { "--- $($_.FullName)"; Get-Content $_.FullName -Tail 40 }
    Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = '.NET Runtime' } -MaxEvents 5 -ErrorAction SilentlyContinue | ForEach-Object Message
    throw ($errors -join "`n")
}
