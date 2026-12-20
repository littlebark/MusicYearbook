<#
    听歌年鉴 / MusicYearbook 构建与部署脚本
    用法：
        .\build.ps1            编译 + 部署到便携版
        .\build.ps1 -Build     只编译
        .\build.ps1 -Deploy    只部署
#>
param(
    [switch]$Build,
    [switch]$Deploy,
    [string]$MusicBeeDir = 'Y:\PortableApps\MusicBee'
)

$ErrorActionPreference = 'Stop'
$Root = $PSScriptRoot
$Src = Join-Path $Root 'src'
$Dist = Join-Path $Root 'dist'
$Dll = Join-Path $Dist 'mb_MusicYearbook.dll'
$Csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'

if (-not $Deploy -or $Build) {
    New-Item -ItemType Directory -Force -Path $Dist | Out-Null
    Write-Host '编译中...' -ForegroundColor Cyan
    & $Csc /nologo /target:library /out:$Dll /optimize+ `
        /r:System.Windows.Forms.dll /r:System.Drawing.dll `
        "/resource:$(Join-Path $Root 'report\build_report.py'),MusicYearbook.build_report.py" `
        "/resource:$(Join-Path $Root 'report\template.html'),MusicYearbook.template.html" `
        "/resource:$(Join-Path $Root 'report\build_report.cmd'),MusicYearbook.build_report.cmd" `
        (Join-Path $Src 'MusicBeeInterface.cs') (Join-Path $Src 'PlayRecord.cs') (Join-Path $Src 'Plugin.cs')
    if ($LASTEXITCODE -ne 0) { throw '编译失败' }
    Write-Host ('编译完成 ' + (Get-Item $Dll).Length + ' bytes') -ForegroundColor Green
}

if (-not $Build -or $Deploy) {
    if (-not (Test-Path $MusicBeeDir)) { throw "找不到 MusicBee 目录：$MusicBeeDir" }
    $plugins = Join-Path $MusicBeeDir 'Plugins'
    $root = Join-Path $MusicBeeDir 'AppData\MusicYearbook'
    Copy-Item $Dll (Join-Path $plugins 'mb_MusicYearbook.dll') -Force
    # 报告脚本（build_report.py / template.html / build_report.cmd）已经编译进 DLL，
    # 插件启动时会自动解包到 AppData\MusicYearbook\report，这里不再单独拷贝。
    Write-Host '已部署到' $MusicBeeDir -ForegroundColor Green
    Write-Host '数据目录：' $root
    Write-Host '提示：新版插件需重启 MusicBee 才会加载。'
}
