# Change the resolution of the documents in the settings window, like a user, then check the saved file. Called by smoke-test.ps1.
param($exe)
. "$PSScriptRoot/common.ps1"
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing
Add-Type -Namespace Native -Name Mouse -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
[DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint x, uint y, uint data, System.IntPtr info);
[DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
'@
[Native.Mouse]::SetProcessDPIAware() | Out-Null
$automation = [Windows.Automation.AutomationElement]
$tree = [Windows.Automation.TreeScope]::Descendants
$settingsPath = "$env:LOCALAPPDATA\FileConverter\Settings.user.xml"

# Same as the end of an installation: the default presets are added to the ones of the user.
function Complete-Installation {
    $process = Start-Process $exe -ArgumentList '--post-install-init' -PassThru
    $process.Handle | Out-Null # Otherwise the exit code is not available.
    if (-not $process.WaitForExit(30000)) { $process | Stop-Process -Force; throw 'The end of the installation is stuck.' }
    if ($process.ExitCode -ne 0) { throw "The end of the installation failed: $($process.ExitCode)." }
}

function Find-Element($parent, $type, $name) {
    $condition = [Windows.Automation.PropertyCondition]::new($automation::ControlTypeProperty, [Windows.Automation.ControlType]::$type)
    for ($i = 0; $i -lt 50; $i++) {
        foreach ($element in $parent.FindAll($tree, $condition)) {
            if ($element.Current.Name -eq $name) { return $element }
            # The name of the presets is in a text inside the item.
            if ($type -eq 'TreeItem') {
                $text = [Windows.Automation.PropertyCondition]::new($automation::NameProperty, $name)
                if ($element.FindFirst([Windows.Automation.TreeScope]::Children, $text)) { return $element }
            }
        }
        Start-Sleep -Milliseconds 200
    }
    throw "$type '$name' not found."
}

# With the mouse: the preset is selected before the text box loses the focus.
function Select-Preset($name) {
    $item = Find-Element $window 'TreeItem' $name
    $item.GetCurrentPattern([Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView()
    Start-Sleep -Milliseconds 300
    $bounds = $item.Current.BoundingRectangle
    [Native.Mouse]::SetCursorPos([int]($bounds.X + 40), [int]($bounds.Y + $bounds.Height / 2)) | Out-Null
    [Native.Mouse]::mouse_event(2, 0, 0, 0, [IntPtr]::Zero)
    [Native.Mouse]::mouse_event(4, 0, 0, 0, [IntPtr]::Zero)
    Start-Sleep -Milliseconds 500
    if (-not $item.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected) { throw "The preset $name is not selected." }
}
function Get-Dpi { (Find-Element $window 'Edit' 'PDF DPI :').GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value }
function Set-Dpi($text) {
    $box = Find-Element $window 'Edit' 'PDF DPI :'
    $box.SetFocus()
    $box.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue($text)
    Start-Sleep -Milliseconds 200
}
# With the keyboard: each character changes the value.
function Enter-Dpi($text) {
    (Find-Element $window 'Edit' 'PDF DPI :').SetFocus()
    [Windows.Forms.SendKeys]::SendWait('^a{BACKSPACE}' + $text)
    Start-Sleep -Milliseconds 300
    Assert-Equal (Get-Dpi) $text 'The typed text'
}
function Get-SliderDpi { (Find-Element $window 'Slider' 'PDF DPI :').GetCurrentPattern([Windows.Automation.RangeValuePattern]::Pattern).Current.Value }
function Assert-Equal($value, $expected, $title) { if ("$value" -ne "$expected") { throw "$title is '$value' instead of '$expected'." } }
# The window stays open after a save, until the user closes it.
function Save-AndClose {
    (Find-Element $window 'Button' 'Save').GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    Find-Element $window 'Text' 'Settings saved.' | Out-Null
    if ($process.WaitForExit(1000)) { throw 'The application has been closed by the save.' }
    $window.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close()
    if (-not $process.WaitForExit(15000)) { throw 'The application is still open after closing the settings window.' }
}
function Save-Screenshot($name) {
    $bounds = $window.Current.BoundingRectangle
    $image = [Drawing.Bitmap]::new([int]$bounds.Width, [int]$bounds.Height)
    [Drawing.Graphics]::FromImage($image).CopyFromScreen([int]$bounds.X, [int]$bounds.Y, 0, 0, $image.Size)
    $image.Save("$screenshots\$name.png")
}

Set-UserSettings 1 @(
    Preset 'PngA' 'Png' 'pdf' 'None' @{}
    Preset 'PngB' 'Png' 'pdf' 'None' @{}
    Preset 'AvifA' 'Avif' 'pdf' 'None' @{}
)
Complete-Installation

$screenshots = (New-Item -ItemType Directory "$env:RUNNER_TEMP\screenshots" -Force).FullName
$process = Start-Process $exe -ArgumentList '--settings' -PassThru
try {
    for ($i = 0; $i -lt 100 -and $process.MainWindowHandle -eq 0; $i++) { Start-Sleep -Milliseconds 200; $process.Refresh() }
    $window = $automation::FromHandle($process.MainWindowHandle)
    $window.SetFocus()

    Select-Preset 'PngA'
    Assert-Equal (Get-Dpi) 200 'The default resolution'
    foreach ($text in '1200', '800', '30', '250.5', 'abc', '') {
        Enter-Dpi $text
        Assert-Equal (Get-SliderDpi) 200 "The resolution after typing '$text'"
    }
    Enter-Dpi '1200'
    Save-Screenshot 'invalid'
    # The invalid text should not stay when another preset is selected.
    Select-Preset 'PngB'
    Assert-Equal (Get-Dpi) 200 'The resolution of PngB after an invalid text'
    Select-Preset 'PngA'
    Enter-Dpi '300'
    Select-Preset 'PngB'
    Assert-Equal (Get-Dpi) 200 'The resolution of PngB after the change of PngA'
    (Find-Element $window 'Edit' 'PDF DPI :').SetFocus()
    [Windows.Forms.SendKeys]::SendWait('^z')
    Start-Sleep -Milliseconds 300
    Assert-Equal (Get-Dpi) 200 'The resolution of PngB after an undo'

    # The arrow keys always go in the right direction, even from a value between the ticks.
    foreach ($test in @{ Key = '{RIGHT}'; From = 210; To = 250 }, @{ Key = '{LEFT}'; From = 290; To = 250 }, @{ Key = '{LEFT}'; From = 210; To = 200 }) {
        Set-Dpi $test.From
        (Find-Element $window 'Slider' 'PDF DPI :').SetFocus()
        [Windows.Forms.SendKeys]::SendWait($test.Key)
        Start-Sleep -Milliseconds 300
        Assert-Equal (Get-SliderDpi) $test.To "The resolution after $($test.Key) from $($test.From)"
        Assert-Equal (Get-Dpi) $test.To 'The text after an arrow key'
    }
    Set-Dpi '350'
    Save-Screenshot 'png'
    # The last valid value is kept, even when the invalid one begins with it.
    Enter-Dpi '120'
    Enter-Dpi '1200'
    Assert-Equal (Get-SliderDpi) 120 'The resolution after typing 120 then 1200'
    Select-Preset 'AvifA'
    Set-Dpi '250'
    Save-Screenshot 'avif'
    Select-Preset 'To Png'
    Set-Dpi '400'
    # Without flac, this preset is the same as in the version 1.2.3, but it is still modified by the user.
    Select-Preset 'To Flac'
    $toggle = (Find-Element $window 'CheckBox' 'flac').GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern)
    Assert-Equal $toggle.Current.ToggleState 'On' 'The state of flac'
    $toggle.Toggle()

    Save-AndClose
}
catch {
    if ($window) { Save-Screenshot 'failure' }
    throw
}
finally {
    if (-not $process.HasExited) { $process | Stop-Process -Force }
}

# The default presets are kept by the next upgrade when they have been modified, and only the modified ones.
foreach ($step in 'save', 'upgrade') {
    if ($step -eq 'upgrade') { Complete-Installation }
    [xml]$settings = Get-Content $settingsPath -Raw
    foreach ($expected in @{ Preset = 'PngA'; Dpi = 300 }, @{ Preset = 'PngB'; Dpi = 120 }, @{ Preset = 'AvifA'; Dpi = 250 }, @{ Preset = 'To Png'; Dpi = 400 }, @{ Preset = 'To Png (paged)'; Dpi = 200 }) {
        $values = $settings.SelectNodes("//ConversionPreset[@Name='$($expected.Preset)']/Settings[@Key='DocumentDpi']") | ForEach-Object { $_.GetAttribute('Value') }
        Assert-Equal ($values -join ', ') $expected.Dpi "The resolution of $($expected.Preset) after the $step"
    }
    $modified = $settings.SelectNodes("//ConversionPreset[not(@IsDefaultSettings='true')]") | ForEach-Object { $_.GetAttribute('Name') } | Sort-Object
    Assert-Equal ($modified -join ', ') 'AvifA, PngA, PngB, To Flac, To Png' "The list of the modified presets after the $step"
}
function Save-Settings {
    $process = Start-Process $exe -ArgumentList '--settings' -PassThru
    try {
        for ($i = 0; $i -lt 100 -and $process.MainWindowHandle -eq 0; $i++) { Start-Sleep -Milliseconds 200; $process.Refresh() }
        $window = $automation::FromHandle($process.MainWindowHandle)
        Save-AndClose
    }
    finally { if (-not $process.HasExited) { $process | Stop-Process -Force } }
    if ((Get-Content $settingsPath -Raw) -notmatch 'ModifiedPresetsDetected="true"') { throw 'The settings have not been saved.' }
}

# The default presets of the older versions are replaced, except the modified one.
$expected = @(([xml](Get-Content "$(Split-Path $exe)\Settings.default.xml" -Raw)).SelectNodes('//ConversionPreset') | ForEach-Object { $_.GetAttribute('Name') }).Count
foreach ($old in @{ Version = '1.2.3'; Commit = '3d6315c' }, @{ Version = '2.0'; Commit = 'db321b6' }, @{ Version = '2.1'; Commit = '892c8cb' }) {
    gh api "repos/$env:GITHUB_REPOSITORY/contents/Application/FileConverter/Settings.default.xml?ref=$($old.Commit)" -H 'Accept: application/vnd.github.raw' > $settingsPath
    if ($LASTEXITCODE -ne 0) { throw "Can not download the settings of the version $($old.Version)." }
    [xml]$settings = Get-Content $settingsPath -Raw
    $settings.SelectSingleNode("//ConversionPreset[@Name='To Jpg']/Settings[@Key='ImageQuality']").SetAttribute('Value', '7')
    $settings.Save($settingsPath)
    # Another Windows account: the application has been upgraded but not its settings. Saving them twice should not change the result.
    if ($old.Version -eq '2.1') { Save-Settings; Save-Settings }
    Complete-Installation
    [xml]$settings = Get-Content $settingsPath -Raw
    $modified = $settings.SelectNodes("//ConversionPreset[not(@IsDefaultSettings='true')]") | ForEach-Object { $_.GetAttribute('Name') }
    Assert-Equal ($modified -join ', ') 'To Jpg' "The list of the modified presets after the upgrade of the version $($old.Version)"
    Assert-Equal $settings.SelectNodes('//ConversionPreset').Count $expected "The number of presets after the upgrade of the version $($old.Version)"
}

Write-Host 'The resolution of the documents can be changed in the settings.'
