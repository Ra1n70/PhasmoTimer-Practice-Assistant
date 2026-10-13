$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$taskDist=Join-Path $PSScriptRoot 'dist'
New-Item -ItemType Directory -Path $taskDist -Force | Out-Null
function Write-TaskZip($destination, $files, $settingsLanguage) {
    # Files are selected explicitly. No game analysis, SDK, logs or personal settings.
    $taskStream=[System.IO.File]::Open($destination,[System.IO.FileMode]::Create)
    $taskArchive=[System.IO.Compression.ZipArchive]::new($taskStream,[System.IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach($taskFile in $files) {
            [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($taskArchive,$taskFile.FullName,$taskFile.Name,[System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
        }
        if($settingsLanguage) {
            $taskSettings=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'settings.example.json') -Raw | ConvertFrom-Json
            $taskSettings.Language=$settingsLanguage
            $taskEntry=$taskArchive.CreateEntry('settings.json')
            $taskWriter=[System.IO.StreamWriter]::new($taskEntry.Open(),[System.Text.UTF8Encoding]::new($false))
            try {$taskWriter.Write(($taskSettings | ConvertTo-Json -Depth 5))} finally {$taskWriter.Dispose()}
        }
    } finally {$taskArchive.Dispose();$taskStream.Dispose()}
}
$taskRuntime=@('PhasmoTimer.exe','PhasmoTimer.dll','PhasmoTimer.deps.json','PhasmoTimer.runtimeconfig.json','Core.dll','README.md','README.zh-CN.md','settings.example.json')
$taskReleaseFiles=@($taskRuntime | ForEach-Object {$taskPath=Join-Path $PSScriptRoot $_;if(-not(Test-Path -LiteralPath $taskPath)){throw "Missing runtime file: $_. Run build.ps1 first."};[PSCustomObject]@{FullName=$taskPath;Name=$_}})
Write-TaskZip (Join-Path $taskDist 'PhasmoTimer-en.zip') $taskReleaseFiles 'en'
Write-TaskZip (Join-Path $taskDist 'PhasmoTimer-zh-CN.zip') $taskReleaseFiles 'zh-CN'
$taskSourceFiles=@(@('README.md','README.zh-CN.md','.gitignore','NuGet.Config','build.ps1','package.ps1','settings.example.json') | ForEach-Object {[PSCustomObject]@{FullName=(Join-Path $PSScriptRoot $_);Name=$_}})
foreach($taskProject in @('Core','Desktop','Tests')) {
    $taskProjectRoot=Join-Path $PSScriptRoot "src\$taskProject"
    $taskSourceFiles+=@(Get-ChildItem -LiteralPath $taskProjectRoot -Recurse -File | Where-Object {
        $_.FullName -notmatch '[\\/](bin|obj)[\\/]' -and $_.Extension -in @('.cs','.csproj','.json')
    } | ForEach-Object {[PSCustomObject]@{FullName=$_.FullName;Name=$_.FullName.Substring($PSScriptRoot.Length+1).Replace('\','/')}})
}
Write-TaskZip (Join-Path $taskDist 'PhasmoTimer-source.zip') $taskSourceFiles $null
Get-ChildItem -LiteralPath $taskDist -Filter 'PhasmoTimer-*.zip' | Select-Object Name,Length
