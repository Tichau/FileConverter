# Install the version 2.2, upgrade it, then check the installed files.
. "$PSScriptRoot/common.ps1"

function Measure-Conversion($version, $exe, $title, $preset, $files, $outputs) {
    $folder = (New-Item -ItemType Directory "$env:RUNNER_TEMP\upgrade-$version-$preset").FullName
    Copy-Item $files $folder
    $arguments = (Get-ChildItem $folder | ForEach-Object { "`"$($_.FullName)`"" }) -join ' '
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $process = Start-Process $exe -ArgumentList "--conversion-preset `"$preset`" $arguments" -PassThru
    # The application exits by itself only when the conversion succeeds.
    if (-not $process.WaitForExit(150000)) { $process | Stop-Process -Force; throw "$title failed with the version $version." }
    $results = @(Get-ChildItem $folder -Exclude (Split-Path $files -Leaf))
    if ($results.Count -ne $outputs) { throw "$title should create $outputs files with the version $version but created $($results.Count)." }
    Write-Host ('Version {0}: {1} in {2:n1}s ({3:n1} MB)' -f $version, $title, $watch.Elapsed.TotalSeconds, (($results | Measure-Object Length -Sum).Sum / 1MB))
}

function Measure-Conversions($version, $exe) {
    Measure-Conversion $version $exe 'Pdf of 10 pages to png' 'ToPng' "$env:RUNNER_TEMP\report.pdf" 10
    Measure-Conversion $version $exe '20 photos of 24 MP to webp, scaled to 25%' 'Quarter' @(1..20 | ForEach-Object { "$env:RUNNER_TEMP\photo$_.jpg" }) 20
}

# Use the default number of simultaneous conversions of the version 2.2.
Set-UserSettings 2 @(
    Preset 'ToPng' 'Png' 'pdf' 'None' @{}
    Preset 'Quarter' 'Webp' 'jpg' 'None' @{ ImageScale = '0.25'; ImageQuality = '80' }
    Preset 'ToMp4' 'Mp4' 'mkv' 'None' @{}
)
$settings = "$env:LOCALAPPDATA\FileConverter\Settings.user.xml"

Set-Content "$env:RUNNER_TEMP\report.ps" @'
/Times-Roman findfont 11 scalefont setfont
10 {
  0 1 54 { 13 mul 60 add 50 exch moveto (Lorem ipsum dolor sit amet, consectetur adipiscing elit, sed do eiusmod tempor incididunt ut labore) show } for
  0 1 140 { dup 140 div 0.4 0.6 setrgbcolor 300 add 20 3 15 rectfill } for
  0 setgray showpage
} repeat
'@
& Middleware/gs/gswin64c.exe -q -sDEVICE=pdfwrite -sPAPERSIZE=a4 -o "$env:RUNNER_TEMP\report.pdf" "$env:RUNNER_TEMP\report.ps"
if ($LASTEXITCODE -ne 0) { throw 'Can not create the test document.' }

# Load a translation from a program next to the application, with the same configuration. Only for information: it doesn't work with the
# version 2.2 either, because nothing tells .NET to search in the Languages folder.
Set-Content "$env:RUNNER_TEMP\language.cs" @'
class Program
{
    static void Main()
    {
        var resources = new System.Resources.ResourceManager("FileConverter.Properties.Resources", System.Reflection.Assembly.Load("FileConverter"));
        System.Console.Write(resources.GetString("ConversionStateFailed", new System.Globalization.CultureInfo("fr-FR")) != resources.GetString("ConversionStateFailed", System.Globalization.CultureInfo.InvariantCulture));
    }
}
'@
function Show-Translation($version, $folder) {
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" -nologo "-out:$folder\language.exe" "$env:RUNNER_TEMP\language.cs"
    Copy-Item "$folder\FileConverter.exe.config" "$folder\language.exe.config"
    Write-Host "Version ${version}: translations loaded: $(& "$folder\language.exe")"
    Remove-Item "$folder\language.exe", "$folder\language.exe.config"
}

& Middleware/ffmpeg/ffmpeg.exe -v error -f lavfi -i "testsrc2=s=1920x1080:d=2:r=30,noise=alls=12:allf=t" -f lavfi -i sine=d=2 -pix_fmt yuv420p -c:v libx264 -preset ultrafast -c:a aac "$env:RUNNER_TEMP\film.mkv"
& Middleware/ffmpeg/ffmpeg.exe -v error -f lavfi -i "testsrc2=s=6000x4000,noise=alls=12" -frames:v 1 -q:v 3 "$env:RUNNER_TEMP\photo1.jpg"
2..20 | ForEach-Object { Copy-Item "$env:RUNNER_TEMP\photo1.jpg" "$env:RUNNER_TEMP\photo$_.jpg" }

$product = Install (Get-Version22) -AllowSkippedFiles
$product | Format-List DisplayName, DisplayVersion
Measure-Conversions $product.DisplayVersion "$installFolder\FileConverter.exe"
Show-Translation $product.DisplayVersion $installFolder

# Modify some default presets, like the settings window of this version. Without flac, To Flac is the same as in the version 1.2.3.
[xml]$xml = Get-Content $settings -Raw
$xml.SelectSingleNode("//ConversionPreset[@Name='To Png']/Settings[@Key='ImageScale']").SetAttribute('Value', '0.5')
$flac = $xml.SelectSingleNode("//ConversionPreset[@Name='To Flac']/InputTypes[.='flac']")
$flac.ParentNode.RemoveChild($flac) | Out-Null
$xml.Save($settings)

$new = Wait-Installer
$extracted = Expand-Installer $new
$products = @(Install $new)
$products | Format-List DisplayName, DisplayVersion
if ($products.Count -ne 1) { throw "$($products.Count) versions are installed after the upgrade." }

if ((Get-Content $settings -Raw) -notmatch '<MaximumNumberOfSimultaneousConversions>0<') { throw 'The settings have not been migrated.' }
[xml]$xml = Get-Content $settings -Raw
$png = @($xml.SelectNodes("//ConversionPreset[@Name='To Png']"))
if ($png.Count -ne 1 -or $png[0].SelectSingleNode("Settings[@Key='ImageScale']/@Value").Value -ne '0.5') { throw 'The modified preset has been lost by the upgrade.' }
$kept = @($xml.SelectNodes("//ConversionPreset[not(@IsDefaultSettings='true')]") | ForEach-Object { $_.GetAttribute('Name') })
if (($kept -join ', ') -ne 'ToPng, Quarter, ToMp4, To Flac, To Png') { throw "Unexpected presets kept by the upgrade: $($kept -join ', ')." }

Test-InstalledFiles $extracted
Measure-Conversions $products[0].DisplayVersion "$installFolder\FileConverter.exe"

# The version 2.2 is stuck with the long videos, so compare with the normal conversion of the new version.
Measure-Conversion 'new' "$installFolder\FileConverter.exe" 'Video of 2s, mkv to mp4' 'ToMp4' "$env:RUNNER_TEMP\film.mkv" 1
(Get-Content $settings -Raw) -replace '<CopyStreamsWhenPossible>true', '<CopyStreamsWhenPossible>false' | Set-Content $settings
Measure-Conversion 'new-without-copy' "$installFolder\FileConverter.exe" 'Video of 2s, mkv to mp4' 'ToMp4' "$env:RUNNER_TEMP\film.mkv" 1
Show-Translation $products[0].DisplayVersion $installFolder

# The explorer keeps the extension loaded during an upgrade, which deletes then creates the registry key: the menu must still find the
# application. Use a copy, to not lock the installed file.
Copy-Item "$installFolder\FileConverterExtension.dll" "$env:RUNNER_TEMP\LoadedExtension.dll"
$paths = [Reflection.Assembly]::LoadFrom("$env:RUNNER_TEMP\LoadedExtension.dll").GetType('FileConverterExtension.PathHelpers')
$paths::GetRegistryValue('DisplayPresetIcons') | Out-Null
Remove-Item 'HKCU:\Software\FileConverter' -Recurse
New-Item 'HKCU:\Software\FileConverter' | Out-Null
foreach ($path in 'C:\Before\FileConverter.exe', "$installFolder\FileConverter.exe") {
    Set-ItemProperty 'HKCU:\Software\FileConverter' 'Path' $path
    if ($paths::FileConverterPath -ne $path) { throw "The loaded extension uses '$($paths::FileConverterPath)' instead of '$path' after an upgrade." }
}

Start-Process msiexec -ArgumentList "/x `"$new`" /qn /norestart" -Wait
if (Test-Path "$installFolder\FileConverter.exe") { throw 'The application is still there after the uninstallation.' }
