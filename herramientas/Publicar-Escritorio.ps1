<#
.SYNOPSIS
    Arma CFDI Manager Escritorio y su instalador (Velopack): la app WPF, la web (carpeta web) y PostgreSQL portátil
    (carpeta pgsql, tomada de un PostgreSQL instalado en este equipo y recortada a lo que usa la app).

    El instalador no lleva .NET ni WebView2: si faltan, los baja e instala Setup (.NET 10 Desktop y ASP.NET Core,
    WebView2 y Visual C++ 2015-2022, que necesita PostgreSQL).

.PARAMETER Version
    Versión a publicar (p. ej. 0.2.0 o 0.2.0-beta.1). Por omisión, VersionPrefix y VersionSuffix de Directory.Build.props
    (la misma versión de la web). Con etiqueta (alpha, beta, rc) se publica como pre-release: las apps instaladas no
    la toman, solo las estables.

.PARAMETER Subir
    Publica la versión en GitHub Releases del repositorio público de descargas (WebsurferMX/CFDIManager-Descargas)
    con la etiqueta escritorio-v{Version}; de ahí se actualizan las apps instaladas. La misma etiqueta se crea en el
    repositorio del código (para las notas de la siguiente versión). Las notas de la versión salen de Ayuda\Novedades.md (Notas-Version.ps1). Usa el acceso a GitHub con el que se hace git push en este equipo, o el
    token de la variable GITHUB_TOKEN si está definida.

.PARAMETER Puente
    Con -Subir, publica también en el repositorio del código (WebsurferMX/CFDIManagerBoveda), donde buscan las apps
    0.1.19 y anteriores. Solo para la versión puente (0.1.20) que las pasa al repositorio de descargas.

.EXAMPLE
    pwsh -File .\herramientas\Publicar-Escritorio.ps1
    pwsh -File .\herramientas\Publicar-Escritorio.ps1 -Version 0.2.0 -Subir
#>
param(
    [string]$Version,
    [string]$Pgsql,
    [switch]$Subir,
    [switch]$Puente
)

$ErrorActionPreference = "Stop"
$raiz = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$proyecto = Join-Path $raiz "CFDIManager.Escritorio\CFDIManager.Escritorio.csproj"
$carpeta = Join-Path $raiz "publish\Escritorio"
$versiones = Join-Path $raiz "publish\Releases"
# Descargas (público): instaladores y actualizaciones. Anterior: el repositorio del código, donde buscaban hasta la 0.1.19.
$repositorio = "https://github.com/WebsurferMX/CFDIManager-Descargas"
$repositorioAnterior = "https://github.com/WebsurferMX/CFDIManagerBoveda"
$destinos = @($repositorio) + @(if ($Puente) { $repositorioAnterior })

$propiedades = Join-Path $raiz "Directory.Build.props"

if (-not $Version) {
    # La versión única de la web y la app (Directory.Build.props): número y etiqueta de estabilidad.
    $grupo = ([xml](Get-Content $propiedades)).Project.PropertyGroup
    $prefijo = "$($grupo.VersionPrefix)".Trim()
    $sufijo = "$($grupo.VersionSuffix)".Trim()
    $Version = if ($sufijo) { "$prefijo-$sufijo" } else { $prefijo }
}
if ($Version -notmatch '^\d+\.\d+\.\d+(-(alpha|beta|rc)(\.\d+)?)?$') {
    throw "Versión no válida: '$Version' (se espera 0.2.0, o con etiqueta 0.2.0-alpha.1, 0.2.0-beta.1 o 0.2.0-rc.1)."
}
$preliminar = $Version.Contains("-")
$nombreEtiqueta = switch -Regex ($Version) { '-alpha' { "Alfa" } '-beta' { "Beta" } '-rc' { "Candidata" } default { "Estable" } }

if (-not $Pgsql) {
    $Pgsql = Get-ChildItem "$env:ProgramFiles\PostgreSQL" -Directory -ErrorAction SilentlyContinue |
        Where-Object { Test-Path (Join-Path $_.FullName "bin\pg_ctl.exe") } |
        Sort-Object { [int]($_.Name -replace '\D', '') } -Descending |
        Select-Object -First 1 -ExpandProperty FullName
}
if (-not $Pgsql -or -not (Test-Path (Join-Path $Pgsql "bin\initdb.exe"))) { throw "No se encontró PostgreSQL; indícalo con -Pgsql." }
$token = $env:GITHUB_TOKEN
if ($Subir -and -not $token) {
    # Sin GITHUB_TOKEN: el mismo acceso con el que se hace git push (Administrador de credenciales de Git), sin preguntar.
    $env:GIT_TERMINAL_PROMPT = "0"
    $env:GCM_INTERACTIVE = "never"
    $credencial = "protocol=https`nhost=github.com`n`n" | git credential fill 2>$null
    $token = ($credencial | Where-Object { $_ -like "password=*" } | Select-Object -First 1) -replace '^password=', ''
}
if ($Subir -and -not $token) {
    throw "No hay acceso a GitHub: haz un git push desde este equipo o define GITHUB_TOKEN con un token que pueda escribir releases."
}

# GitHub no deja publicar dos veces la misma versión: se revisa antes de compilar.
if ($Subir) {
    $etiqueta = "escritorio-v$Version"
    foreach ($destino in $destinos) {
        $api = $destino -replace '^https://github.com/', 'https://api.github.com/repos/'
        try {
            Invoke-RestMethod "$api/releases/tags/$etiqueta" `
                -Headers @{ Authorization = "Bearer $token"; "User-Agent" = "Publicar-Escritorio" } | Out-Null
            throw "La versión $Version ya está publicada en $destino ($etiqueta). Sube VersionPrefix (o la etiqueta) en Directory.Build.props o usa -Version."
        }
        catch [Microsoft.PowerShell.Commands.HttpResponseException] {
            if ($_.Exception.Response.StatusCode.value__ -ne 404) { throw }
            # 404: la versión no existe todavía, se puede publicar.
        }
    }
}

Write-Host "CFDI Manager Escritorio $Version ($nombreEtiqueta)"

# ---------- app y web (solo Windows x64, sin .NET dentro) ----------
if (Test-Path $carpeta) { Remove-Item $carpeta -Recurse -Force }

Write-Host "Publicando la app..."
dotnet publish $proyecto -c Release -r win-x64 --self-contained false -p:Version=$Version -o $carpeta --nologo -v q
if ($LASTEXITCODE -ne 0) { throw "Falló la publicación de CFDIManager.Escritorio." }

Write-Host "Publicando la web..."
dotnet publish (Join-Path $raiz "CFDIManager.Web\CFDIManager.Web.csproj") -c Release -r win-x64 --self-contained false -p:Version=$Version `
    -o (Join-Path $carpeta "web") --nologo -v q
if ($LASTEXITCODE -ne 0) { throw "Falló la publicación de CFDIManager.Web." }

# ---------- PostgreSQL portátil ----------
Write-Host "Copiando PostgreSQL desde $Pgsql..."
$destinoPg = Join-Path $carpeta "pgsql"

# bin: los programas que usa la app (y los de diagnóstico) con todas las DLL, menos wxWidgets (de StackBuilder).
$programas = "postgres.exe", "initdb.exe", "pg_ctl.exe", "pg_dump.exe", "pg_restore.exe", "psql.exe",
             "pg_isready.exe", "pg_controldata.exe", "pg_resetwal.exe"
New-Item -ItemType Directory -Force (Join-Path $destinoPg "bin") | Out-Null
Get-ChildItem (Join-Path $Pgsql "bin") -File |
    Where-Object { ($_.Extension -eq ".dll" -and $_.Name -notlike "wx*") -or $programas -contains $_.Name } |
    Copy-Item -Destination (Join-Path $destinoPg "bin")

# lib: solo las DLL que carga el servidor (sin bibliotecas de enlace .lib ni pgxs).
robocopy (Join-Path $Pgsql "lib") (Join-Path $destinoPg "lib") *.dll /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) { throw "Falló la copia de pgsql\lib." }

# share: todo menos las traducciones; de esas, solo español.
robocopy (Join-Path $Pgsql "share") (Join-Path $destinoPg "share") /E /XD locale doc /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) { throw "Falló la copia de pgsql\share." }
$espanol = Join-Path $Pgsql "share\locale\es"
if (Test-Path $espanol) {
    robocopy $espanol (Join-Path $destinoPg "share\locale\es") /E /NFL /NDL /NJH /NJS /NP | Out-Null
}

foreach ($requerido in "bin\postgres.exe", "bin\initdb.exe", "bin\pg_ctl.exe", "bin\pg_dump.exe", "lib\plpgsql.dll", "share\postgres.bki") {
    if (-not (Test-Path (Join-Path $destinoPg $requerido))) { throw "Falta pgsql\$requerido en el paquete." }
}

$mb = [math]::Round(((Get-ChildItem $carpeta -Recurse -File | Measure-Object Length -Sum).Sum / 1MB), 0)
Write-Host "Carpeta lista: $carpeta ($mb MB sin comprimir)"

# ---------- instalador y paquetes de actualización (Velopack) ----------
Push-Location $raiz
try {
    dotnet tool restore | Out-Null

    # Se empieza de cero y se baja de GitHub solo lo ya publicado: paquetes armados antes en este equipo (pruebas)
    # no deben mezclarse con lo publicado. Con la versión anterior a la mano, Velopack arma además el delta.
    if (Test-Path $versiones) { Remove-Item $versiones -Recurse -Force }
    New-Item -ItemType Directory -Force $versiones | Out-Null
    dotnet vpk download github --repoUrl $repositorio -o $versiones 2>$null | Out-Null

    # Notas de la versión: lo nuevo en Ayuda\Novedades.md desde la versión anterior (Notas-Version.ps1). Van en el
    # paquete y en GitHub Releases, de donde las muestra la CGA Intranet.
    $notas = & (Join-Path $PSScriptRoot "Notas-Version.ps1") -Version $Version
    $archivoNotas = Join-Path $versiones "notas-$Version.md"
    Set-Content $archivoNotas $notas -Encoding utf8

    Write-Host "Armando el instalador..."
    dotnet vpk pack `
        --releaseNotes $archivoNotas `
        --packId CFDIManager.Escritorio `
        --packVersion $Version `
        --runtime win-x64 `
        --packDir $carpeta `
        --mainExe CFDIManagerEscritorio.exe `
        --packTitle "CFDI Manager" `
        --packAuthors "NickSoft Inc" `
        --icon (Join-Path $raiz "CFDIManager.Escritorio\app.ico") `
        --framework "net10-x64-desktop,net10-x64-aspnetcore,webview2,vcredist143-x64" `
        --outputDir $versiones
    if ($LASTEXITCODE -ne 0) { throw "Falló vpk pack." }

    $setup = Get-ChildItem $versiones -Filter "*Setup.exe" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    Write-Host ("Instalador: {0} ({1:N0} MB)" -f $setup.FullName, ($setup.Length / 1MB))

    if ($Subir) {
        foreach ($destino in $destinos) {
            Write-Host "Publicando en GitHub Releases de $destino (escritorio-v$Version)..."
            dotnet vpk upload github --repoUrl $destino --token $token -o $versiones `
                --publish --releaseName "CFDI Manager Escritorio $Version" --tag "escritorio-v$Version" @(if ($preliminar) { "--pre" })
            if ($LASTEXITCODE -ne 0) { throw "Falló la publicación en $destino." }
        }

        # Etiqueta en el repositorio del código: Notas-Version.ps1 compara Novedades.md entre etiquetas escritorio-v….
        # Con -Puente ya la creó la publicación en ese repositorio.
        git -C $raiz fetch --tags --quiet origin 2>$null
        if (-not (git -C $raiz tag -l "escritorio-v$Version")) {
            git -C $raiz tag "escritorio-v$Version"
            git -C $raiz push origin "escritorio-v$Version"
            if ($LASTEXITCODE -ne 0) { throw "No se pudo subir la etiqueta escritorio-v$Version al repositorio del código." }
        }

        foreach ($destino in $destinos) {
            & (Join-Path $PSScriptRoot "Notas-Version.ps1") -Version $Version -Subir -Token $token -Repositorio ($destino -replace '^https://github.com/', '')
            Write-Host "Publicada: $destino/releases/tag/escritorio-v$Version"
        }
    }
}
finally {
    Pop-Location
}
