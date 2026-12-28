#requires -Version 7.6
# Run in a fresh pwsh -STA after building x64 Debug.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
$root = (Resolve-Path "$PSScriptRoot\..").Path
$lib = "$root\PrePoMax\bin\x64\Debug\lib"
foreach ($dll in 'CaeGlobals','CaeJob','CaeMesh','CaeModel','UserControls','vtkControl','PrePoMax') {
    [void][Reflection.Assembly]::LoadFrom("$lib\$dll.dll")
}

if ([PrePoMax.Globals]::ForkName -cne 'PrePoMaxShear' -or
    !(Test-Path "$lib\..\PrePoMaxShear.exe") -or
    [CaeGlobals.ProjectFile]::SavePath('model', [CaeGlobals.ProjectFile]::Extension) -cne 'model.pmxsh' -or
    ![CaeGlobals.ProjectFile]::IsProject('model.PMXSH') -or
    ![CaeGlobals.ProjectFile]::IsProject('model.pmx') -or
    [CaeGlobals.ProjectFile]::IsProject('model.pmxor')) { throw 'Project name or extension' }
Write-Output 'PrePoMaxShear project extensions passed'

$cases = [CaeJob.RadiossParallel]::Defaults(6, 12, $true)
if ($cases -ne '1, 2, 4, 6, 12, 6×1, 12×1') { throw "Unexpected defaults: $cases" }
if ([CaeJob.RadiossParallel]::Defaults(10, 20, $false) -ne '1, 2, 4, 6, 8, 10, 20' -or
    [CaeJob.RadiossParallel]::Defaults(4, 4, $true) -ne '1, 2, 4, 4×1' -or
    [CaeJob.RadiossParallel]::Defaults(1, 1, $true) -ne '1') { throw 'Unexpected CPU combinations' }
Write-Output "Benchmark defaults passed: $cases"

$settings = [PrePoMax.SolverSettings]::new()
$solverView = [PrePoMax.Settings.ViewSolverSettings]::new($settings)
if (!$solverView.RadiossBundled -or $settings.RadiossExe -notlike '*\Solver\OpenCourant\exec\starter_win64_sp.exe') {
    throw 'Expected the bundled solver by default'
}
$solverView.RadiossDoublePrecision = $true
if ($settings.RadiossExe -notlike '*\starter_win64.exe') { throw 'Expected DP starter' }
$bundle = "$root\PrePoMax\bin\x64\Debug\Solver\OpenCourant"
$external = "$bundle\exec\starter_win64_sp.exe"
if ([CaeJob.RadiossParallel]::FindMpi($external) -ne "$bundle\extlib\intelOneAPI_runtime\win64\mpiexec.exe") {
    throw 'Expected bundled MPI'
}
foreach ($builtIn in $false,$true,$false) {
    $solverView.RadiossBundled = $builtIn
    $props = [ComponentModel.TypeDescriptor]::GetProperties($solverView)
    if ($props['RadiossDoublePrecision'].IsBrowsable -ne $builtIn -or $props['RadiossExe'].IsBrowsable -eq $builtIn) { throw 'Starter visibility' }
    if (!$builtIn -and !$assignedStarter) { $solverView.RadiossExe = $external; $assignedStarter = $true }
    if (($settings.RadiossExe -eq $external) -eq $builtIn) { throw 'Starter selection' }
}
$settingsPath = Join-Path $env:TEMP ([guid]::NewGuid().ToString() + '.json')
[PrePoMax.SettingsContainer]::OverrideFileName = $settingsPath
try {
    $container = [PrePoMax.SettingsContainer]::new()
    $container.Solver.RadiossExe = $external
    $container.Solver.RadiossBundled = $true
    $container.Solver.RadiossDoublePrecision = $true
    $container.SaveToFile($settingsPath)
    $loaded = [PrePoMax.SettingsContainer]::new()
    $loaded.LoadFromFile()
    if (!$loaded.Solver.RadiossDoublePrecision -or !$loaded.Solver.RadiossBundled) { throw 'Lost solver choice' }
    $loaded.Solver.RadiossBundled = $false
    if ($loaded.Solver.RadiossExe -ne $external) { throw 'Lost external path' }
    $old = Get-Content $settingsPath -Raw | ConvertFrom-Json
    $old.Solver.PSObject.Properties.Remove('radiossSource')
    $old | ConvertTo-Json -Depth 60 | Set-Content $settingsPath
    $loaded.LoadFromFile()
    if ($loaded.Solver.RadiossBundled -or $loaded.Solver.RadiossExe -ne $external) { throw 'Legacy solver migration' }
} finally { [PrePoMax.SettingsContainer]::OverrideFileName = $null }
$solverView.Reset()
if (!$solverView.RadiossBundled -or $solverView.RadiossDoublePrecision) { throw 'Expected built-in SP after reset' }
Write-Output 'Bundled solver, MPI, external path and settings migration passed'
foreach ($smp in $false,$true,$false) {
    $solverView.RadiossSmp = $smp
    $props = [ComponentModel.TypeDescriptor]::GetProperties($solverView)
    if ($props['RadiossProcesses'].IsBrowsable -eq $smp -or $props['RadiossThreads'].IsBrowsable -ne $smp) {
        throw 'Unexpected OpenRadioss settings visibility'
    }
}
if ([PrePoMax.Forms.ViewAnalysisJob].GetProperty('Threads')) { throw 'Per-job thread editor still exists' }
Write-Output 'Solver mode visibility passed'

# Check the managed/native boundary before exercising any view controls.
$header = Get-Content "$root\vtkNative\include\vtkNativeWidgets.h" -Raw
$ids = @{}
foreach ($name in [Enum]::GetNames([vtkControl.Native.VtkNativeNavigation])) {
    $id = [int][vtkControl.Native.VtkNativeNavigation]::$name
    $key = 'VTKN_NAVIGATE_' + ($name -creplace '([a-z])([A-Z])','$1_$2').ToUpperInvariant()
    if ($ids.ContainsKey($id) -or $header -notmatch "\b$key\s*=\s*$id\b") {
        throw "Duplicate or mismatched navigation command $key ($id)"
    }
    $ids[$id] = $name
}
if ($ids[10001] -ne 'SetShiftZoom') { throw 'Missing Shift zoom command' }

foreach ($language in 'English','한국어','日本語','简体中文') {
    [CaeGlobals.UiText]::Initialize($language, [cultureinfo]::CurrentCulture)
    $splash = [PrePoMax.Forms.FrmSplash]::new()
    try {
        $header = $splash.Controls['forkHeader']
        $original = $splash.Controls['originalSplash']
        $gap = $header.Controls['forkGap']
        if ($header.BackColor.ToArgb() -ne $original.BackgroundImage.GetPixel(10,10).ToArgb() -or
            $gap.Height -le 0 -or $gap.Bottom -ne $header.Height -or $gap.BackColor -ne [Drawing.Color]::White) {
            throw 'Unexpected fork header color or spacing'
        }
        $repo = $header.Controls['llRepository']
        $title = $header.Controls['labForkTitle']
        $subtitle = $header.Controls['labForkSubtitle']
        if ($title.Text -ne [PrePoMax.Globals]::ForkTitle -or $subtitle.Text -ne 'Unofficial fork of PrePoMax' -or
            !$title.Font.Equals($original.Controls['labProgramName'].Font) -or $title.Bounds.IntersectsWith($subtitle.Bounds) -or
            $repo.Text -ne [PrePoMax.Globals]::ForkRepository -or $repo.Bounds.IntersectsWith($title.Bounds) -or
            $repo.Bounds.IntersectsWith($subtitle.Bounds) -or !$header.ClientRectangle.Contains($repo.Bounds) -or
            $repo.PreferredWidth -gt $repo.Width -or $title.PreferredWidth -gt $title.Width) {
            throw 'Invalid separate fork header'
        }
        foreach ($expanded in $false,$true) {
            $splash.ShowHelp = $expanded
            $splash.PerformLayout()
            if ($original.Top -ne $header.Bottom -or $original.Bottom -ne $splash.ClientSize.Height -or
                !$original.BackgroundImage -or $original.Controls['labProgramName'].Text -ne [PrePoMax.Globals]::ProgramName -or
                $original.Controls['llHomePage'].Text -ne 'PrePoMax' -or $original.Controls['lSponsors'].Text -ne 'Sponsors' -or
                $original.Controls['label1'].Text -ne 'Technology Contributors' -or $original.Controls['llClose'].Text -ne 'Close' -or
                !$original.Controls['lHelp'].Text.Contains('CalculiX')) { throw 'Unexpected original splash content' }
        }
        Write-Output "Separate splash headers passed: $($title.Text) / $($original.Controls['labProgramName'].Text)"
    } finally { $splash.Dispose() }
}

[CaeGlobals.UiText]::Initialize([CaeGlobals.UiText]::SystemLanguage, [cultureinfo]::GetCultureInfo('ja-JP'))
if (![CaeGlobals.UiText]::Enabled -or [CaeGlobals.UiText]::Get('File') -ne 'ファイル' -or [CaeGlobals.UiText]::Get('Cancel') -ne 'キャンセル') {
    throw 'System ja-JP localization failed'
}
[CaeGlobals.UiText]::Initialize('ja', [cultureinfo]::InvariantCulture)
if (![CaeGlobals.UiText]::Enabled -or [CaeGlobals.UiText]::Get('Mesh') -ne 'メッシュ') {
    throw 'Explicit ja localization failed'
}
[CaeGlobals.UiText]::Initialize([CaeGlobals.UiText]::SystemLanguage, [cultureinfo]::GetCultureInfo('zh-CN'))
if (![CaeGlobals.UiText]::Enabled -or [CaeGlobals.UiText]::Get('File') -ne '文件' -or [CaeGlobals.UiText]::Get('OK') -ne '确定') {
    throw 'System zh-CN localization failed'
}
[CaeGlobals.UiText]::Initialize([CaeGlobals.UiText]::SystemLanguage, [cultureinfo]::GetCultureInfo('zh-TW'))
if ([CaeGlobals.UiText]::Enabled) { throw 'zh-TW should fall back to English' }
[CaeGlobals.UiText]::Initialize('zh-CN', [cultureinfo]::InvariantCulture)
if (![CaeGlobals.UiText]::Enabled -or [CaeGlobals.UiText]::Get('Mesh') -ne '网格') {
    throw 'Explicit zh-CN localization failed'
}
$generalView = [PrePoMax.Settings.ViewGeneralSettings]::new([PrePoMax.GeneralSettings]::new())
$langProp = [ComponentModel.TypeDescriptor]::GetProperties($generalView)['Language']
$langValues = @($langProp.StatandardValues | ForEach-Object { $_.Value })
if ($langValues -notcontains [CaeGlobals.UiText]::Japanese) { throw 'Missing ja in general settings' }
if ($langValues -notcontains [CaeGlobals.UiText]::ChineseSimplified) { throw 'Missing zh-CN in general settings' }
Write-Output 'ja and zh-CN localization checks passed'

[CaeGlobals.UiText]::Initialize('한국어', [cultureinfo]::CurrentCulture)
if ([CaeGlobals.UiText]::Get('Reload Geometry...') -ne '모델링 다시 불러오기...') { throw 'Missing reload label' }
$old = [CaeModel.FeModel]::new('Test', $null, $false, $null)
$incoming = [CaeModel.FeModel]::new('Revision', $null, $false, $null)
$stl=(Resolve-Path "$root/APIs/Python/Test_Scripts/Models/cube.stl").Path
$name = $old.ImportGeometryFromStlFile($stl)[0]
$other = $old.ImportGeometryFromStlFile($stl)[0]
foreach ($id in $old.Geometry.Parts[$other].NodeLabels) {
    $node = $old.Geometry.Nodes[$id]
    $node.Y += 2
    $old.Geometry.Nodes[$id] = $node
}
$newName = $incoming.ImportGeometryFromStlFile($stl)[0]
$matches=[Collections.Generic.Dictionary[string,string]]::new()
$matches.Add($newName,$name)
$type = [PrePoMax.FrmMain].Assembly.GetType('PrePoMax.FrmReloadParts')
$flags = [Reflection.BindingFlags]'Instance,NonPublic'
$dialog = $type.GetConstructors($flags)[0].Invoke(@($old.Geometry,$incoming.Geometry,$matches))
try {
    $grid = $type.GetField('_grid',$flags).GetValue($dialog)
    $bitmap = [Drawing.Bitmap]::new($grid.Width,$grid.Height)
    try { $grid.DrawToBitmap($bitmap,[Drawing.Rectangle]::new(0,0,$bitmap.Width,$bitmap.Height)) }
    finally { $bitmap.Dispose() }
    $images = $type.GetField('_images',$flags).GetValue($dialog)
    if ($images.Count -ne 3 -or $grid[3,1].Value -or $grid[2,0].Value -ne "대체`r`n→" -or
        $grid[2,0].InheritedStyle.WrapMode -ne 'True') { throw 'Unexpected part comparison' }
    function Test-ReloadOutline($image, $y) {
        $ink = [Drawing.Color]::FromArgb(34,42,50).ToArgb()
        $runs = 0
        $onLine = $false
        for ($x = 0; $x -lt $image.Width; $x++) {
            $dark = $image.GetPixel($x,$y).ToArgb() -eq $ink
            if ($dark -and !$onLine) { $runs++ }
            $onLine = $dark
        }
        if ($runs -ne 3) { throw "Expected two outlines and one visible cube edge, found $runs" }
    }
    foreach ($image in $images.Values) {
        if ($image.GetPixel(96,96).A -eq 0) { throw 'Blank cube thumbnail' }
        Test-ReloadOutline $image 96
    }
    $views = $type.GetField('_views',$flags).GetValue($dialog)
    $grid.ClearSelection()
    foreach ($view in $views) { Test-ReloadOutline $view.Image 300 }
    if ($views[1].Image.GetPixel(420,100).A -ne 0) { throw 'Incoming model was independently fitted' }
    for ($x = 0; $x -lt 840; $x++) {
        if ($views[0].Image.GetPixel($x,300).A -ne $views[1].Image.GetPixel($x,300).A) {
            throw 'Identical geometry must be aligned across both model previews'
        }
    }
    $grid.Rows[0].Selected = $true
    $lower = $views[0].Image.GetPixel(420,300)
    $upper = $views[0].Image.GetPixel(420,100)
    $paired = $views[1].Image.GetPixel(420,300)
    if ($lower.A -ne 255 -or $lower.B -le $lower.R -or $paired.B -le $paired.R -or
        $upper.A -eq 0 -or $upper.A -ge 255) { throw 'Y-up model highlight or opacity failed' }
    $grid.CurrentCell = $grid[0,1]
    if ($views[0].Image.GetPixel(420,100).A -ne 255 -or $views[0].Image.GetPixel(420,300).A -ge 255 -or
        $views[1].Image.GetPixel(420,300).A -ne $upper.A) { throw 'Unpaired selection failed' }
    $grid.ClearSelection()
    if ($views[0].Image.GetPixel(420,300).A -ne 255 -or $views[1].Image.GetPixel(420,300).A -ne 255) {
        throw 'Overview selection was not cleared'
    }
    $swap = $type.GetMethod('Swap',$flags)
    $choice = $type.GetProperty('Selection',$flags)
    $swap.Invoke($dialog,@(0,1,1))
    if ($choice.GetValue($dialog).Item1[0] -ne $other) { throw 'Pair swap failed' }
    $swap.Invoke($dialog,@(1,2,1))
    if ($choice.GetValue($dialog).Item1[0] -ne '+') { throw 'Unpair failed' }
    $grid.ClearSelection()
    $grid.CurrentCell = $grid[3,2]
    $grid.Rows[2].Selected = $true
    if ($views[0].Image.GetPixel(420,100).A -ne $upper.A -or $views[0].Image.GetPixel(420,300).A -ne $upper.A -or
        $views[0].Image.GetPixel(0,0).A -ne 0 -or $views[1].Image.GetPixel(420,300).ToArgb() -ne $paired.ToArgb()) {
        throw 'Incoming-only selection should dim the entire current model'
    }
    $grid.CurrentCell = $grid[0,3]
    if ($views[0].Image.GetPixel(420,100).A -ne 255 -or $views[1].Image.GetPixel(420,300).A -ne 255) {
        throw 'Empty drop row should restore both models'
    }
    $click = $grid.GetType().GetMethod('OnCellContentClick',$flags)
    $click.Invoke($grid,@([Windows.Forms.DataGridViewCellEventArgs]::new(1,0)))
    $click.Invoke($grid,@([Windows.Forms.DataGridViewCellEventArgs]::new(4,1)))
    $selection = $choice.GetValue($dialog)
    if ($selection.Item1[0] -ne '-' -or $selection.Item2[0] -ne $name) { throw 'Delete failed' }
    $type.GetMethod('ResetRows',$flags).Invoke($dialog,@())
    if ($choice.GetValue($dialog).Item1[0] -ne $name) { throw 'Reset mapping failed' }
} finally { $dialog.Dispose() }
Write-Output 'Reload thumbnails, swap, unpair, delete and reset passed'
$warningTree = [UserControls.ModelTree]::new()
$warningNodes = [UserControls.CodersLabTreeView]::new()
try {
    $warningModel = [CaeModel.FeModel]::new('Test', $null, $false, $null)
    $warningStep = [CaeModel.StaticStep]::new('Step', $false)
    $warningModel.StepCollection.AddStep($warningStep, $false)
    $fixed = [CaeModel.FixedBC]::new('Fixed', 'LostFace', 'SurfaceName', $false)
    $warningStep.BoundaryConditions.Add($fixed.Name, $fixed)
    $parent = $warningNodes.Nodes.Add('BCs')
    $child = $parent.Nodes.Add($fixed.Name)
    $child.Tag = $fixed
    $status = [UserControls.ModelTree].GetMethod('SetNodeStatus', [Reflection.BindingFlags]'Instance,NonPublic')
    $changed = [Collections.Generic.List[Tuple[CaeGlobals.NamedClass,string]]]::new()
    [void]$warningModel.CheckValidity($changed)
    $status.Invoke($warningTree, @($child))
    if ($fixed.Valid -or $child.BackColor -ne [Drawing.Color]::Yellow) { throw 'Missing fixed BC warning' }
    $fixed.RegionType = 'NodeSetName'
    $fixed.RegionName = 'Repaired'
    $warningModel.Mesh.NodeSets.Add('Repaired', [CaeMesh.FeNodeSet]::new('Repaired', [int[]]@(1)))
    [void]$warningModel.CheckValidity($changed)
    $status.Invoke($warningTree, @($child))
    if (!$fixed.Valid -or $child.BackColor -eq [Drawing.Color]::Yellow) { throw 'Fixed BC warning not cleared' }
} finally { $warningNodes.Dispose(); $warningTree.Dispose() }
Write-Output 'Missing face highlights the fixed BC and repair clears the warning'
$selectionController = [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject([PrePoMax.Controller])
$selectionController.Selection = [CaeGlobals.Selection]::new()
$picker = [PrePoMax.FrmSelectItemSet]::new($selectionController)
try {
    $ignore = [PrePoMax.FrmMain].GetMethod('IgnoreEmptyRegionPick', [Reflection.BindingFlags]'Static,NonPublic')
    if (!$ignore.Invoke($null, @($true, $null, $null)) -or
        $ignore.Invoke($null, @($false, $null, $null)) -or
        $ignore.Invoke($null, @($true, [double[]]@(0,0,0), $null)) -or
        $ignore.Invoke($null, @($true, $null, [double[][]]::new(6)))) {
        throw 'Only empty picks with the region picker open should be ignored'
    }
    $list = $picker.Controls['selectionList']
    $flags = [Reflection.BindingFlags]'Instance,NonPublic'
    $update = $picker.GetType().GetMethod('ShowSelectionIds', $flags)
    $toggle = $picker.GetType().GetMethod('btnMoreLess_Click', $flags)
    $ids = [int[]]@(7, 230007, 120007, 10007)
    $update.Invoke($picker, @([CaeGlobals.vtkSelectItem]::Geometry, $ids))
    if ($list.Columns[0].Text -ne '유형' -or $list.Columns[1].Text -ne 'ID') { throw 'Selection headers' }
    foreach ($i in 0..3) {
        $row = $list.Items[$i]
        if ($row.Text -ne @('파트','표면','모서리','꼭짓점')[$i] -or $row.SubItems[1].Text -ne "$($ids[$i])") {
            throw "Unexpected selection row $i $($row.Text)"
        }
    }
    $buttons = @{btnDeleteRow='삭제'; btnClearSelection='모두 삭제'; btnUndoSelection='되돌리기'}
    if ($list.MultiSelect -or $picker.Controls['btnDeleteRow'].Enabled) { throw 'Unexpected initial row selection' }
    [void]$list.Handle
    $list.Items[1].Selected = $true
    if (!$picker.Controls['btnDeleteRow'].Enabled) { throw 'Delete should enable for one row' }
    foreach ($anchor in 'gbGeometry','btnSelectAll','gbGeometry') {
        foreach ($key in $buttons.Keys) {
            $button = $picker.Controls[$key]
            if ($button.Text -ne $buttons[$key] -or $button.Width -lt $button.PreferredSize.Width -or
                $button.Bottom -ge $picker.Controls['label1'].Top -or $button.Right -ge $list.Left) {
                throw "Selection button $key $($button.Text) $($button.Bounds) $($button.PreferredSize)"
            }
        }
        if ($list.Left -le $picker.Controls[$anchor].Right -or $list.Right -gt $picker.ClientSize.Width -or
            $list.Bottom -gt $picker.ClientSize.Height) { throw "Selection layout $anchor $($list.Bounds) $($picker.ClientSize)" }
        $toggle.Invoke($picker, @($null,$null))
    }
    $update.Invoke($picker, @([CaeGlobals.vtkSelectItem]::Node, [int[]]@(7)))
    if ($picker.Controls['btnDeleteRow'].Enabled) { throw 'Delete should disable on refresh' }
    if ($list.Items[0].Text -ne '절점') { throw 'Mesh selection' }
    $update.Invoke($picker, @([CaeGlobals.vtkSelectItem]::None, [int[]]@()))
    if ($list.VirtualListSize) { throw 'Selection list not cleared' }
    $selectionController.Selection.SelectItem = [CaeGlobals.vtkSelectItem]::Node
    $selectionController.Selection.Add([CaeGlobals.SelectionNodeIds]::new('Add', $false, $ids, $true))
    $selectionController.Selection.Add([CaeGlobals.SelectionNodeIds]::new('Subtract', $false, [int[]]@(7,10007), $true))
    $argsForUpdate = [object[]]::new(1)
    $argsForUpdate[0] = [int[]]@(10,11,12,13,14)
    $picker.GetType().GetMethod('UpdateSelectionList', $flags).Invoke($picker, $argsForUpdate)
    if ($list.VirtualListSize -ne 2 -or $list.Items[0].Text -ne '모서리' -or $list.Items[1].Text -ne '표면') {
        throw 'Expected the picked geometry after subtraction'
    }
    $remove = $selectionController.GetType().GetMethod('AppendRowRemoval', $flags)
    $remove.Invoke($selectionController, @([CaeGlobals.vtkSelectItem]::Geometry, 120007))
    $picker.GetType().GetMethod('UpdateSelectionList', $flags).Invoke($picker, $argsForUpdate)
    if ($list.VirtualListSize -ne 1 -or $list.Items[0].SubItems[1].Text -ne '230007') { throw 'Single row removal' }
    $selectionController.Selection.RemoveLast($true)
    $picker.GetType().GetMethod('UpdateSelectionList', $flags).Invoke($picker, $argsForUpdate)
    if ($list.VirtualListSize -ne 2) { throw 'Undo row removal' }
} finally { $picker.Dispose() }
Write-Output 'Selection list passed'

function Test-StepProperties($view) {
    $grid = [UserControls.TabEnabledPropertyGrid]::new()
    try {
        $grid.SelectedObject = $view
        $props = @($grid.SelectedGridItem.Parent.Parent.GridItems | ForEach-Object { $_.GridItems } |
            ForEach-Object { $_.PropertyDescriptor.Name })
        if ($view.GetBase().OpenRadioss) {
            $expected = @('Name','TimePeriod','OutputMode','MassScaling','StepFactor','EstimatedRuntime','TimingSource')
            if ($view.MassScaling) { $expected += 'MinimumStep' }
            if ($view.OutputMode -eq 'TimeInterval') { $expected += 'OutputTimeInterval' }
            else { $expected += 'OutputIntervals' }
            if (Compare-Object $expected $props) { throw "Unexpected step properties $props" }
        } else {
            if ($props -notcontains 'SolverType' -or $props -notcontains 'OutputFrequency') {
                throw "Missing standard dynamic settings: $props"
            }
            foreach ($key in 'OutputMode','OutputTimeInterval','OutputIntervals','MassScaling','StepFactor','MinimumStep','TimingSource','EstimatedRuntime') {
                if ($props -contains $key) { throw "OpenRadioss setting visible in a standard dynamic step: $key" }
            }
        }
    } finally { $grid.Dispose() }
}
$standard = [CaeModel.DynamicStep]::new('Normal')
Test-StepProperties ([PrePoMax.ViewDynamicStep]::new($standard, $true))
$standard.SolutionProcedure = 'ExplicitExplicit'
foreach ($mode in 'Increments','TimeInterval','EqualIntervals') {
    $standard.OutputMode = $mode
    Test-StepProperties ([PrePoMax.ViewDynamicStep]::new($standard, $true))
    if ($standard.OutputMode -ne $mode) { throw 'Editing changed the saved output schedule' }
}
$step = [CaeModel.DynamicStep]::CreateOpenRadioss('Step-1')
$view = [PrePoMax.ViewDynamicStep]::new($step, $true)
Test-StepProperties $view
$view.MassScaling = $true
$view.MinimumStep = 1e-5
$view.OutputMode = 'TimeInterval'
Test-StepProperties $view
$view.MassScaling = $false
if ($step.TargetStep -ne 0) { throw 'Mass scaling still enabled' }
$view.MassScaling = $true
if ($step.TargetStep -ne 1e-5) { throw 'Minimum increment lost' }
'Navigation, splash and dynamic step checks passed.'

# Exercise the actual grid view HWND. The editor receives value clicks separately.
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public class GridSample {
    public bool AutoSize { get; set; }
    [System.ComponentModel.Description("설명 문구를 선택해 복사합니다.")]
    public DayOfWeek Day { get; set; }
}
public static class GridMouse {
    [DllImport("user32.dll")]
    public static extern IntPtr SendMessage(IntPtr handle, int msg, IntPtr flags, IntPtr point);
}
'@
$form = [System.Windows.Forms.Form]::new()
$sample = [GridSample]::new()
try {
    $form.Opacity = 0
    $form.ShowInTaskbar = $false
    $form.Size = [Drawing.Size]::new(560,640)
    $grid = [UserControls.TabEnabledPropertyGrid]::new()
    $grid.Dock = 'Fill'
    $form.Controls.Add($grid)
    $grid.SelectedObject = $sample
    $form.Show()
    $surface = $grid.Controls | Where-Object { $_.GetType().Name -eq 'PropertyGridView' }
    [void]$surface.Focus()
    $height = $surface.GetType().GetProperty('RowHeight',52).GetValue($surface) + 1
    function Invoke-LabelDoubleClick([IntPtr]$point) {
        foreach ($msg in 0x201,0x202,0x203,0x202) {
            [void][GridMouse]::SendMessage($surface.Handle,$msg,[int]($msg -ne 0x202),$point)
        }
        [System.Windows.Forms.Application]::DoEvents()
    }
    $row = 0
    $items = $grid.SelectedGridItem.Parent.Parent.GridItems | ForEach-Object { $_.GridItems }
    foreach ($property in 'AutoSize','Day') {
        $item = $items | Where-Object { $_.PropertyDescriptor.Name -eq $property }
        $grid.SelectedGridItem = $item
        [System.Windows.Forms.Application]::DoEvents()
        $row++
        $point = [IntPtr](([int](($row + 0.5) * $height) -shl 16) + 60)
        $before = $sample.$property
        Invoke-LabelDoubleClick $point
        if ($grid.SelectedGridItem -ne $item -or $sample.$property -ne $before) {
            throw "Label double-click changed $property from $before to $($sample.$property)"
        }
    }
    $help = $grid.Controls | Where-Object { $_.GetType().Name -eq 'HelpPane' }
    $initialHelp = $help.Height
    $initialGrid = $surface.Height
    $start = $help.Top - 1
    function Send-DividerMouse([int]$message, [int]$y) {
        [void][GridMouse]::SendMessage($grid.Handle,$message,[int]($message -ne 0x202),($y -shl 16)+60)
    }
    Send-DividerMouse 0x201 $start
    foreach ($delta in 40,20) {
        Send-DividerMouse 0x200 ($start - $delta)
        if ($help.Height -ne $initialHelp + $delta -or $surface.Height -ne $initialGrid - $delta) {
            throw "Help did not resize during drag: $initialHelp -> $($help.Height), delta $delta"
        }
    }
    Send-DividerMouse 0x202 ($start - 20)
    if ($grid.Capture -or $help.Height -ne $initialHelp + 20) { throw 'Divider release changed height' }
    Send-DividerMouse 0x201 ($help.Top - 1)
    $grid.Capture = $false
    Send-DividerMouse 0x200 $start
    if ($help.Height -ne $initialHelp + 20) { throw 'Divider still moving after losing capture' }
    'Live help resizing and capture release passed.'
    $description = $help.Controls | ForEach-Object { $_.Controls } |
        Where-Object { $_ -is [Windows.Forms.TextBox] -and $_.Text -like '설명 문구*' }
    if (!$description.ReadOnly -or !$description.Visible) { throw 'Missing selectable help text' }
    foreach ($action in @(@(0x201,1,1),@(0x200,1,65),@(0x202,0,65))) {
        [void][GridMouse]::SendMessage($description.Handle,$action[0],$action[1],(5 -shl 16)+$action[2])
    }
    if ($description.SelectedText -notlike '설*') { throw 'Help text drag failed' }
    [void]$surface.Focus()
    $category = $grid.SelectedGridItem.Parent
    $point = [IntPtr](([int]($height / 2) -shl 16) + 60)
    foreach ($expected in $false,$true) {
        Invoke-LabelDoubleClick $point
        if ($category.Expanded -ne $expected) { throw 'Category double-click failed' }
    }
} finally {
    $form.Dispose()
}
'Boolean, enum and category double-clicks passed.'
