<#
.SYNOPSIS
    Publica la versión actual del código y actualiza el servicio de Windows CFDIManager.

.DESCRIPTION
    Para cuando el servicio ya está instalado (ver Instalar-Servicio.ps1). Este script:
      1. Compila y publica CFDIManager.Web en Release a una carpeta temporal.
      2. Pide permisos de administrador (UAC) para detener el servicio. Si en 60 s no se detiene,
         cierra su proceso para no dejarlo a medias.
      3. Copia la publicación a la carpeta del servicio sin tocar appsettings.Production.json
         ni la carpeta Storage (datos del servidor).
      4. Arranca el servicio y comprueba que responde.

    Se puede ejecutar desde una consola normal; Windows pedirá confirmar con UAC:

        pwsh -File .\herramientas\Actualizar-Servicio.ps1
#>
param(
    [string]$Carpeta = 'C:\CFDIManager',
    [int]$Puerto = 5000,
    # Uso interno: la parte que corre ya como administrador.
    [string]$Publicacion
)

$ErrorActionPreference = 'Stop'
$servicio = 'CFDIManager'

if (-not $Publicacion) {
    # 1. Publicar (no requiere administrador)
    $raiz = Split-Path $PSScriptRoot -Parent
    $Publicacion = Join-Path ([IO.Path]::GetTempPath()) 'CFDIManager-publicacion'
    if (Test-Path $Publicacion) { Remove-Item $Publicacion -Recurse -Force }

    Write-Host 'Publicando CFDIManager.Web (Release)...'
    dotnet publish (Join-Path $raiz 'CFDIManager.Web\CFDIManager.Web.csproj') -c Release -o $Publicacion -nologo -v q
    if ($LASTEXITCODE -ne 0) { throw 'La publicación falló; el servicio no se tocó.' }
    if (Test-Path (Join-Path $Publicacion 'Storage')) { throw 'La publicación trae una carpeta Storage; revisa el .csproj.' }

    # 2. El resto como administrador, en otra ventana; su salida queda en un log.
    #    No se usa -Wait: con el pwsh instalado como herramienta de .NET regresaba antes de que la ventana
    #    terminara. Se espera a que el log tenga su línea final (OK, ATENCIÓN o ERROR).
    $log = Join-Path $Publicacion 'actualizar.log'
    try {
        Start-Process pwsh -Verb RunAs -ArgumentList @(
            '-NoProfile', '-File', "`"$PSCommandPath`"",
            '-Carpeta', "`"$Carpeta`"", '-Puerto', $Puerto, '-Publicacion', "`"$Publicacion`"")
    }
    catch {
        Write-Host "No se abrió la ventana de administrador (¿se canceló el UAC?): $($_.Exception.Message) El servicio no se tocó." -ForegroundColor Red
        return
    }

    $limite = (Get-Date).AddMinutes(6)
    while ((Get-Date) -lt $limite -and -not ((Test-Path $log) -and (Select-String -Path $log -Pattern '^(OK|ATENCIÓN|ERROR)' -Quiet))) {
        Start-Sleep -Seconds 2
    }

    if (Test-Path $log) { Get-Content $log }
    else { Write-Host 'No hubo resultado en 6 minutos; revisa la ventana de administrador y el estado del servicio.' -ForegroundColor Red }
    return
}

$log = Join-Path $Publicacion 'actualizar.log'
function Registrar([string]$texto) { $texto | Out-File $log -Append -Encoding utf8 }

try {
    # 3. Detener (si en 60 s no se detiene, se cierra su proceso), copiar y arrancar
    $inicio = Get-Date
    Stop-Service $servicio -Force -NoWait

    $detenido = $false
    for ($i = 0; $i -lt 60 -and -not $detenido; $i++) {
        Start-Sleep -Seconds 1
        $detenido = (Get-Service $servicio).Status -eq 'Stopped'
    }

    if (-not $detenido) {
        $proceso = (Get-CimInstance Win32_Service -Filter "Name='$servicio'").ProcessId
        if ($proceso) { Stop-Process -Id $proceso -Force }
        (Get-Service $servicio).WaitForStatus('Stopped', '00:00:30')
        Registrar "El servicio no se detuvo en 60 s; se cerró su proceso ($proceso)."
    }
    else {
        Registrar "Servicio detenido en $([int]((Get-Date) - $inicio).TotalSeconds) s."
    }

    robocopy $Publicacion $Carpeta /E /XD Storage /XF appsettings.Production.json actualizar.log /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "robocopy terminó con código $LASTEXITCODE." }
    Registrar "Archivos copiados a $Carpeta."

    Start-Service $servicio

    # 4. Prueba
    $ok = $false
    for ($i = 0; $i -lt 40 -and -not $ok; $i++) {
        Start-Sleep -Seconds 3
        try {
            $r = Invoke-WebRequest "http://localhost:$Puerto/cuenta/login" -UseBasicParsing -TimeoutSec 5
            $ok = $r.StatusCode -eq 200
        } catch { }
    }

    if ($ok) { Registrar "OK: el servicio está $((Get-Service $servicio).Status) y responde en http://localhost:$Puerto" }
    else { Registrar "ATENCIÓN: el servicio está $((Get-Service $servicio).Status) pero no respondió en 2 minutos. Revisa el Visor de eventos." }
}
catch {
    Registrar "ERROR: $_"
    Start-Service $servicio -ErrorAction SilentlyContinue
}
