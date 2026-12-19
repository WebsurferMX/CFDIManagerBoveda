<#
.SYNOPSIS
    Notas de una versión de CFDI Manager Escritorio: lo que se agregó a CFDIManager.Web\Ayuda\Novedades.md (Registro de
    cambios) desde la versión anterior. Las usa Publicar-Escritorio.ps1 como notas de la versión en GitHub Releases, que
    muestra la CGA Intranet en "Novedades".

    Compara Novedades.md en la etiqueta git de la versión anterior (escritorio-v…) con el de esta versión (su etiqueta,
    o el código actual si aún no se publica) y toma cada apartado ### nuevo o modificado, agrupado por su fecha.

.PARAMETER Version
    Versión de la que se arman las notas (p. ej. 0.1.20).

.PARAMETER Subir
    Escribe las notas en la versión ya publicada en GitHub (escritorio-v{Version}). Sirve para llenar las notas de
    versiones anteriores. Usa GITHUB_TOKEN o el acceso con el que se hace git push en este equipo.

.PARAMETER Repositorio
    Repositorio de GitHub con las versiones (por omisión el de descargas, WebsurferMX/CFDIManager-Descargas).

.EXAMPLE
    pwsh -File .\herramientas\Notas-Version.ps1 -Version 0.1.19
    pwsh -File .\herramientas\Notas-Version.ps1 -Version 0.1.19 -Subir
#>
param(
    [Parameter(Mandatory)][string]$Version,
    [switch]$Subir,
    [string]$Token,
    [string]$Repositorio = "WebsurferMX/CFDIManager-Descargas"
)

$ErrorActionPreference = "Stop"
# git entrega Novedades.md en UTF-8; sin esto PowerShell lo lee con la página de códigos de la consola (acentos rotos).
[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)
$raiz = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$archivo = "CFDIManager.Web/Ayuda/Novedades.md"
$api = "https://api.github.com/repos/$Repositorio"

function Get-Etiquetas {
    git -C $raiz fetch --tags --quiet origin 2>$null
    git -C $raiz tag -l "escritorio-v*" | ForEach-Object {
        $v = $null
        if ([System.Management.Automation.SemanticVersion]::TryParse(($_ -replace '^escritorio-v', ''), [ref]$v)) {
            [pscustomobject]@{ Etiqueta = $_; Version = $v }
        }
    }
}

# Apartados ### de Novedades.md con su fecha (## …). Clave: fecha + título + texto, para notar cambios.
function Get-Apartados([string]$texto) {
    $fecha = ""; $actual = $null
    foreach ($linea in ($texto -split "`r?`n")) {
        if ($linea -match '^## (.+)$') { $fecha = $Matches[1].Trim(); $actual = $null; continue }
        if ($linea -match '^### ') {
            $actual = [pscustomobject]@{ Fecha = $fecha; Lineas = [System.Collections.Generic.List[string]]::new() }
            $actual.Lineas.Add($linea)
            $actual
            continue
        }
        if ($actual) { $actual.Lineas.Add($linea) }
    }
}
function Get-Clave($a) { "$($a.Fecha)|$((($a.Lineas -join "`n").Trim()) -replace '\s+', ' ')" }

function Read-Novedades([string]$ref) {
    $contenido = git -C $raiz show "${ref}:$archivo" 2>$null
    if ($LASTEXITCODE -ne 0) { return "" }
    $contenido -join "`n"
}

$actual = [System.Management.Automation.SemanticVersion]::new(($Version -replace '^escritorio-v', ''))
$etiquetas = @(Get-Etiquetas)
$etiquetaPropia = $etiquetas | Where-Object { $_.Version -eq $actual } | Select-Object -First 1
$hasta = if ($etiquetaPropia) { $etiquetaPropia.Etiqueta } else { "HEAD" }

# Anterior: la versión más alta menor que esta; para una estable, solo entre estables.
$anterior = $etiquetas |
    Where-Object { $_.Version -lt $actual -and ($actual.PreReleaseLabel -or -not $_.Version.PreReleaseLabel) } |
    Sort-Object Version -Descending | Select-Object -First 1

$antes = @{}
if ($anterior) { Get-Apartados (Read-Novedades $anterior.Etiqueta) | ForEach-Object { $antes[(Get-Clave $_)] = $true } }
$nuevos = @(Get-Apartados (Read-Novedades $hasta) | Where-Object { -not $antes.ContainsKey((Get-Clave $_)) })

$sb = [System.Text.StringBuilder]::new()
$fecha = $null
foreach ($a in $nuevos) {
    if ($a.Fecha -ne $fecha) {
        [void]$sb.AppendLine("## $($a.Fecha)").AppendLine()
        $fecha = $a.Fecha
    }
    [void]$sb.AppendLine((($a.Lineas -join "`n").TrimEnd())).AppendLine()
}
$notas = if ($sb.Length) { $sb.ToString().TrimEnd() } else { "Mejoras internas y correcciones." }

if (-not $Subir) { return $notas }

if (-not $Token) { $Token = $env:GITHUB_TOKEN }
if (-not $Token) {
    $env:GIT_TERMINAL_PROMPT = "0"; $env:GCM_INTERACTIVE = "never"
    $credencial = "protocol=https`nhost=github.com`n`n" | git credential fill 2>$null
    $Token = ($credencial | Where-Object { $_ -like "password=*" } | Select-Object -First 1) -replace '^password=', ''
}
if (-not $Token) { throw "No hay acceso a GitHub: haz un git push desde este equipo o define GITHUB_TOKEN." }

$encabezados = @{ Authorization = "Bearer $Token"; "User-Agent" = "Notas-Version"; Accept = "application/vnd.github+json" }
$release = Invoke-RestMethod "$api/releases/tags/escritorio-v$actual" -Headers $encabezados
Invoke-RestMethod "$api/releases/$($release.id)" -Method Patch -Headers $encabezados -ContentType "application/json; charset=utf-8" `
    -Body ([System.Text.Encoding]::UTF8.GetBytes((@{ body = $notas } | ConvertTo-Json))) | Out-Null
Write-Host ("Notas de escritorio-v{0} actualizadas en GitHub ({1} apartado(s), desde {2})." -f $actual, $nuevos.Count,
    $(if ($anterior) { $anterior.Etiqueta } else { "el inicio" }))
