param(
    [Parameter(Mandatory = $true)]
    [string]$RequestFile,
    [Parameter(Mandatory = $true)]
    [string]$ResponseFile
)

$ErrorActionPreference = "Stop"

# STEP 7 Classic COM constants (from S7ABATCX.DLL TypeLib)
$S7_BLOCK_CONTAINER = 1138689
$S7_SOURCE_CONTAINER = 1122308

$S7_BLOCK_TYPE_MAP = @{
    1138945 = "FB"
    1138946 = "FC"
    1138947 = "DB"
    1138948 = "OB"
    1138949 = "SDB"
    1138950 = "UDT"
    1138951 = "SFC"
    1138952 = "SFB"
    1138953 = "VAT"
    1138955 = "SDBs"
}

$S7_ADDR_PRIORITY_MAP = @{
    0 = "Absolute (pre-v5.2)"
    1 = "Symbolic (pre-v5.2)"
    2 = "Absolute (since v5.2)"
    3 = "Symbolic (since v5.2)"
}

function Write-JsonResponse {
    param([hashtable]$Payload)
    $json = $Payload | ConvertTo-Json -Depth 12
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText($ResponseFile, $json, $utf8NoBom)
}

function Safe-GetProp {
    param($Obj, [string]$PropName, $Default = $null)
    try {
        $val = $Obj.$PropName
        if ($null -eq $val) { return $Default }
        return $val
    } catch {
        return $Default
    }
}

function Resolve-S7pPath {
    param([string]$InputPath)
    if ([string]::IsNullOrWhiteSpace($InputPath)) { return $null }
    if (Test-Path -LiteralPath $InputPath -PathType Leaf) {
        return (Resolve-Path -LiteralPath $InputPath).Path
    }
    if (Test-Path -LiteralPath $InputPath -PathType Container) {
        $s7p = Get-ChildItem -LiteralPath $InputPath -Filter "*.s7p" -File | Select-Object -First 1
        if ($null -ne $s7p) {
            return $s7p.FullName
        }
    }
    return $null
}

function Resolve-S7Project {
    param($Simatic, [string]$ProjectRef)
    if ([string]::IsNullOrWhiteSpace($ProjectRef)) {
        throw "Project name or .s7p path is required."
    }

    $resolvedPath = Resolve-S7pPath -InputPath $ProjectRef
    $resolvedDir = if ($null -ne $resolvedPath) { (Split-Path $resolvedPath -Parent).TrimEnd('\', '/') } else { $ProjectRef.TrimEnd('\', '/') }

    # 1. Check already registered projects first (by Name or LogPath folder)
    foreach ($proj in $Simatic.Projects) {
        $pName = [string](Safe-GetProp $proj "Name" "")
        $pPath = ([string](Safe-GetProp $proj "LogPath" "")).TrimEnd('\', '/')
        if ($pName -ieq $ProjectRef) { return $proj }
        if (-not [string]::IsNullOrWhiteSpace($pPath)) {
            if ($pPath -ieq $resolvedDir -or ($null -ne $resolvedPath -and $pPath -ieq $resolvedPath.TrimEnd('\', '/'))) {
                return $proj
            }
        }
    }

    # 2. Try direct COM lookup by .s7p path or project name
    $target = if ($null -ne $resolvedPath) { $resolvedPath } else { $ProjectRef }
    try {
        $proj = $Simatic.Projects.Item($target)
        if ($null -ne $proj) { return $proj }
    } catch {
        throw "Could not open STEP 7 project '$ProjectRef' (tried '$target'): $($_.Exception.Message)"
    }
    throw "STEP 7 project '$ProjectRef' not found."
}

function Get-AllProjectPrograms {
    param($Project)
    $programs = @()
    $seen = @{}

    # Direct programs on Project (STEP 7 COM typically lists all S7 programs here)
    try {
        foreach ($prog in $Project.Programs) {
            $lp = [string](Safe-GetProp $prog "LogPath" (Safe-GetProp $prog "Name" ""))
            if (-not $seen.ContainsKey($lp)) {
                $seen[$lp] = $true
                $programs += [PSCustomObject]@{
                    Program     = $prog
                    StationName = ""
                    ModuleName  = ""
                }
            }
        }
    } catch {}

    # Also traverse Stations -> Modules -> Programs for station/module metadata
    try {
        foreach ($station in $Project.Stations) {
            $stName = [string](Safe-GetProp $station "Name" "")
            $modules = Safe-GetProp $station "Modules" $null
            if ($null -eq $modules) { continue }
            foreach ($mod in $modules) {
                $modName = [string](Safe-GetProp $mod "Name" "")
                $modProgs = Safe-GetProp $mod "Programs" $null
                if ($null -eq $modProgs) { continue }
                foreach ($prog in $modProgs) {
                    $lp = [string](Safe-GetProp $prog "LogPath" (Safe-GetProp $prog "Name" ""))
                    if ($seen.ContainsKey($lp)) {
                        foreach ($entry in $programs) {
                            $elp = [string](Safe-GetProp $entry.Program "LogPath" (Safe-GetProp $entry.Program "Name" ""))
                            if ($elp -eq $lp) {
                                $entry.StationName = $stName
                                $entry.ModuleName = $modName
                            }
                        }
                    } else {
                        $seen[$lp] = $true
                        $programs += [PSCustomObject]@{
                            Program     = $prog
                            StationName = $stName
                            ModuleName  = $modName
                        }
                    }
                }
            }
        }
    } catch {}

    return ,$programs
}

function Resolve-S7Program {
    param($Project, [string]$ProgramName)
    $all = Get-AllProjectPrograms -Project $Project
    if ($all.Count -eq 0) {
        throw "No S7 programs found in project '$(Safe-GetProp $Project 'Name' '')'."
    }
    if ([string]::IsNullOrWhiteSpace($ProgramName)) {
        return $all[0]
    }
    foreach ($item in $all) {
        $pName = [string](Safe-GetProp $item.Program "Name" "")
        $pPath = [string](Safe-GetProp $item.Program "LogPath" "")
        if ($pName -ieq $ProgramName -or $pPath -ieq $ProgramName) {
            return $item
        }
    }
    $avail = ($all | ForEach-Object { Safe-GetProp $_.Program "Name" "" }) -join ", "
    throw "Program '$ProgramName' not found. Available programs: $avail"
}

function Get-BlockContainer {
    param($Program)
    foreach ($obj in $Program.Next) {
        $ct = Safe-GetProp $obj "ConcreteType" 0
        $nm = [string](Safe-GetProp $obj "Name" "")
        if ($ct -eq $S7_BLOCK_CONTAINER -or $nm -ieq "Blocks") {
            return $obj
        }
    }
    throw "Blocks container not found in S7 program '$(Safe-GetProp $Program 'Name' '')'."
}

function Normalize-BlockKey {
    param([string]$Name)
    return ($Name -replace "\s+", "").ToUpperInvariant()
}

$simatic = $null
try {
    $rawReq = [System.IO.File]::ReadAllText($RequestFile, [System.Text.Encoding]::UTF8)
    $req = $rawReq | ConvertFrom-Json
    $action = [string]$req.action

    $simatic = New-Object -ComObject "Simatic.Simatic.1"
    $simatic.UnattendedServerMode = $true

    switch ($action) {
        "ping" {
            $projCount = 0
            try { $projCount = [int]$simatic.Projects.Count } catch {}
            Write-JsonResponse @{
                ok   = $true
                data = @{
                    com_progid       = "Simatic.Simatic.1"
                    process_bits     = ([IntPtr]::Size * 8)
                    registered_count = $projCount
                    unattended_mode  = [bool](Safe-GetProp $simatic "UnattendedServerMode" $true)
                }
            }
        }

        "list_projects" {
            $items = @()
            foreach ($proj in $simatic.Projects) {
                $progNames = @()
                try {
                    foreach ($pg in $proj.Programs) {
                        $progNames += [string](Safe-GetProp $pg "Name" "")
                    }
                } catch {}
                $items += @{
                    name         = [string](Safe-GetProp $proj "Name" "")
                    log_path     = [string](Safe-GetProp $proj "LogPath" "")
                    project_type = Safe-GetProp $proj "Type" $null
                    comment      = [string](Safe-GetProp $proj "Comment" "")
                    version      = [string](Safe-GetProp $proj "Version" "")
                    programs     = @($progNames)
                }
            }
            Write-JsonResponse @{ ok = $true; data = @{ projects = @($items) } }
        }

        "list_programs" {
            $proj = Resolve-S7Project -Simatic $simatic -ProjectRef ([string]$req.project)
            $all = Get-AllProjectPrograms -Project $proj
            $items = @()
            foreach ($entry in $all) {
                $pg = $entry.Program
                $hasSym = $false
                try { $hasSym = ($null -ne $pg.SymbolTable) } catch {}
                $addrPrio = $null
                $addrPrioLabel = ""
                try {
                    $bc = Get-BlockContainer -Program $pg
                    $addrPrio = [int](Safe-GetProp $bc "AddressPriority" -1)
                    if ($addrPrio -ge 0 -and $S7_ADDR_PRIORITY_MAP.ContainsKey($addrPrio)) {
                        $addrPrioLabel = $S7_ADDR_PRIORITY_MAP[$addrPrio]
                    }
                } catch {}
                $items += @{
                    name                   = [string](Safe-GetProp $pg "Name" "")
                    log_path               = [string](Safe-GetProp $pg "LogPath" "")
                    station_name           = $entry.StationName
                    module_name            = $entry.ModuleName
                    has_symbol_table       = $hasSym
                    address_priority       = $addrPrio
                    address_priority_label = $addrPrioLabel
                }
            }
            Write-JsonResponse @{
                ok   = $true
                data = @{
                    project_name = [string](Safe-GetProp $proj "Name" "")
                    project_path = [string](Safe-GetProp $proj "LogPath" "")
                    programs     = @($items)
                }
            }
        }

        "list_blocks" {
            $proj = Resolve-S7Project -Simatic $simatic -ProjectRef ([string]$req.project)
            $pgEntry = Resolve-S7Program -Project $proj -ProgramName ([string]$req.program)
            $bc = Get-BlockContainer -Program $pgEntry.Program
            $filterTypes = @()
            if ($null -ne $req.block_types) {
                $filterTypes = @($req.block_types | ForEach-Object { ([string]$_).ToUpperInvariant() })
            }

            $blocks = @()
            foreach ($blk in $bc.Next) {
                $ct = [int](Safe-GetProp $blk "ConcreteType" 0)
                $bType = if ($S7_BLOCK_TYPE_MAP.ContainsKey($ct)) { $S7_BLOCK_TYPE_MAP[$ct] } else { "OTHER" }
                if ($filterTypes.Count -gt 0 -and ($filterTypes -notcontains $bType)) {
                    continue
                }
                $blocks += @{
                    name               = [string](Safe-GetProp $blk "Name" "")
                    block_type         = $bType
                    concrete_type      = $ct
                    symbolic_name      = [string](Safe-GetProp $blk "SymbolicName" "")
                    language           = [string](Safe-GetProp $blk "Language" "")
                    size               = [int](Safe-GetProp $blk "Size" 0)
                    author             = [string](Safe-GetProp $blk "Creator" "")
                    family             = [string](Safe-GetProp $blk "Family" "")
                    header_name        = [string](Safe-GetProp $blk "HeaderName" "")
                    header_version     = [string](Safe-GetProp $blk "HeaderVersion" "")
                    comment            = [string](Safe-GetProp $blk "Comment" "")
                    know_how_protected = [bool](Safe-GetProp $blk "KnowHowProtection" $false)
                    is_encrypted       = [bool](Safe-GetProp $blk "IsEncrypted" $false)
                }
            }
            Write-JsonResponse @{
                ok   = $true
                data = @{
                    project_name = [string](Safe-GetProp $proj "Name" "")
                    program_name = [string](Safe-GetProp $pgEntry.Program "Name" "")
                    blocks       = @($blocks)
                }
            }
        }

        "export_block_source" {
            $proj = Resolve-S7Project -Simatic $simatic -ProjectRef ([string]$req.project)
            $pgEntry = Resolve-S7Program -Project $proj -ProgramName ([string]$req.program)
            $bc = Get-BlockContainer -Program $pgEntry.Program
            $targetKey = Normalize-BlockKey -Name ([string]$req.block_name)
            $outFile = [string]$req.output_file
            $flags = if ($null -ne $req.flags) { [int]$req.flags } else { 128 } # S7GSFDoOverwrite

            $found = $null
            foreach ($blk in $bc.Next) {
                $bName = [string](Safe-GetProp $blk "Name" "")
                $bSym = [string](Safe-GetProp $blk "SymbolicName" "")
                if ((Normalize-BlockKey $bName) -eq $targetKey -or ($bSym -ne "" -and (Normalize-BlockKey $bSym) -eq $targetKey)) {
                    $found = $blk
                    break
                }
            }
            if ($null -eq $found) {
                throw "Block '$($req.block_name)' not found in program '$(Safe-GetProp $pgEntry.Program 'Name' '')'."
            }

            $parentDir = Split-Path -Path $outFile -Parent
            if ($parentDir -and -not (Test-Path -LiteralPath $parentDir)) {
                New-Item -ItemType Directory -Path $parentDir -Force | Out-Null
            }
            $found.GenerateSource($outFile, $flags)
            Write-JsonResponse @{
                ok   = $true
                data = @{
                    block_name    = [string](Safe-GetProp $found "Name" "")
                    symbolic_name = [string](Safe-GetProp $found "SymbolicName" "")
                    output_file   = $outFile
                    exists        = (Test-Path -LiteralPath $outFile)
                }
            }
        }

        "export_all_blocks_source" {
            $proj = Resolve-S7Project -Simatic $simatic -ProjectRef ([string]$req.project)
            $pgEntry = Resolve-S7Program -Project $proj -ProgramName ([string]$req.program)
            $bc = Get-BlockContainer -Program $pgEntry.Program
            $outDir = [string]$req.output_dir
            $flags = if ($null -ne $req.flags) { [int]$req.flags } else { 128 } # S7GSFDoOverwrite
            $filterTypes = @("OB", "FB", "FC", "DB", "UDT")
            if ($null -ne $req.block_types -and @($req.block_types).Count -gt 0) {
                $filterTypes = @($req.block_types | ForEach-Object { ([string]$_).ToUpperInvariant() })
            }

            if (-not (Test-Path -LiteralPath $outDir)) {
                New-Item -ItemType Directory -Path $outDir -Force | Out-Null
            }

            $exported = @()
            $skipped = @()
            foreach ($blk in $bc.Next) {
                $ct = [int](Safe-GetProp $blk "ConcreteType" 0)
                $bType = if ($S7_BLOCK_TYPE_MAP.ContainsKey($ct)) { $S7_BLOCK_TYPE_MAP[$ct] } else { "OTHER" }
                if ($filterTypes -notcontains $bType) { continue }

                $bName = [string](Safe-GetProp $blk "Name" "")
                $safeFile = ($bName -replace "[^A-Za-z0-9_]", "_") + ".awl"
                $filePath = Join-Path $outDir $safeFile
                try {
                    $blk.GenerateSource($filePath, $flags)
                    $exported += @{
                        block_name    = $bName
                        block_type    = $bType
                        symbolic_name = [string](Safe-GetProp $blk "SymbolicName" "")
                        file_path     = $filePath
                    }
                } catch {
                    $skipped += @{
                        block_name = $bName
                        block_type = $bType
                        reason     = $_.Exception.Message
                    }
                }
            }
            Write-JsonResponse @{
                ok   = $true
                data = @{
                    program_name = [string](Safe-GetProp $pgEntry.Program "Name" "")
                    output_dir   = $outDir
                    exported     = @($exported)
                    skipped      = @($skipped)
                }
            }
        }

        "export_program_structure" {
            $proj = Resolve-S7Project -Simatic $simatic -ProjectRef ([string]$req.project)
            $pgEntry = Resolve-S7Program -Project $proj -ProgramName ([string]$req.program)
            $outFile = [string]$req.output_file
            $parentDir = Split-Path -Path $outFile -Parent
            if ($parentDir -and -not (Test-Path -LiteralPath $parentDir)) {
                New-Item -ItemType Directory -Path $parentDir -Force | Out-Null
            }
            $pgEntry.Program.ExportProgramStructure($outFile, $true, 0)
            Write-JsonResponse @{
                ok   = $true
                data = @{
                    program_name = [string](Safe-GetProp $pgEntry.Program "Name" "")
                    output_file  = $outFile
                    exists       = (Test-Path -LiteralPath $outFile)
                }
            }
        }

        "export_symbol_table" {
            $proj = Resolve-S7Project -Simatic $simatic -ProjectRef ([string]$req.project)
            $pgEntry = Resolve-S7Program -Project $proj -ProgramName ([string]$req.program)
            $symTab = $pgEntry.Program.SymbolTable
            if ($null -eq $symTab) {
                throw "Program '$(Safe-GetProp $pgEntry.Program 'Name' '')' has no SymbolTable."
            }
            $outFile = [string]$req.output_file
            $parentDir = Split-Path -Path $outFile -Parent
            if ($parentDir -and -not (Test-Path -LiteralPath $parentDir)) {
                New-Item -ItemType Directory -Path $parentDir -Force | Out-Null
            }
            if (Test-Path -LiteralPath $outFile) {
                Remove-Item -LiteralPath $outFile -Force
            }
            $symTab.Export($outFile)
            Write-JsonResponse @{
                ok   = $true
                data = @{
                    program_name = [string](Safe-GetProp $pgEntry.Program "Name" "")
                    output_file  = $outFile
                    exists       = (Test-Path -LiteralPath $outFile)
                }
            }
        }

        "import_symbol_table" {
            $proj = Resolve-S7Project -Simatic $simatic -ProjectRef ([string]$req.project)
            $pgEntry = Resolve-S7Program -Project $proj -ProgramName ([string]$req.program)
            $symTab = $pgEntry.Program.SymbolTable
            if ($null -eq $symTab) {
                throw "Program '$(Safe-GetProp $pgEntry.Program 'Name' '')' has no SymbolTable."
            }
            $inFile = [string]$req.input_file
            if (-not (Test-Path -LiteralPath $inFile)) {
                throw "Import SDF file does not exist: $inFile"
            }
            $backupFile = [string]$req.backup_file
            if (-not [string]::IsNullOrWhiteSpace($backupFile)) {
                $bDir = Split-Path -Path $backupFile -Parent
                if ($bDir -and -not (Test-Path -LiteralPath $bDir)) {
                    New-Item -ItemType Directory -Path $bDir -Force | Out-Null
                }
                if (Test-Path -LiteralPath $backupFile) {
                    Remove-Item -LiteralPath $backupFile -Force
                }
                $symTab.Export($backupFile)
            }
            # Flags: 0=Insert, 1=OverwriteNameLeading, 2=OverwriteOperandLeading
            $flags = if ($null -ne $req.flags) { [int]$req.flags } else { 2 }
            $symTab.Import($inFile, $flags)
            try { $simatic.Save() } catch {}
            Write-JsonResponse @{
                ok   = $true
                data = @{
                    program_name = [string](Safe-GetProp $pgEntry.Program "Name" "")
                    imported_from = $inFile
                    backup_file   = $backupFile
                    flags         = $flags
                }
            }
        }

        "set_address_priority" {
            $proj = Resolve-S7Project -Simatic $simatic -ProjectRef ([string]$req.project)
            $pgEntry = Resolve-S7Program -Project $proj -ProgramName ([string]$req.program)
            $bc = Get-BlockContainer -Program $pgEntry.Program
            $oldVal = [int](Safe-GetProp $bc "AddressPriority" -1)
            $newVal = [int]$req.priority
            $bc.AddressPriority = $newVal
            try { $simatic.Save() } catch {}
            Write-JsonResponse @{
                ok   = $true
                data = @{
                    program_name = [string](Safe-GetProp $pgEntry.Program "Name" "")
                    old_priority = $oldVal
                    new_priority = $newVal
                    label        = if ($S7_ADDR_PRIORITY_MAP.ContainsKey($newVal)) { $S7_ADDR_PRIORITY_MAP[$newVal] } else { "" }
                }
            }
        }

        default {
            throw "Unknown action: $action"
        }
    }
} catch {
    Write-JsonResponse @{
        ok    = $false
        error = $_.Exception.Message
        detail = ($_ | Out-String)
    }
    exit 1
} finally {
    if ($null -ne $simatic) {
        try { [System.Runtime.InteropServices.Marshal]::ReleaseComObject($simatic) | Out-Null } catch {}
    }
}
