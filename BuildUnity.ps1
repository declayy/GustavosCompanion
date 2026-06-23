# BuildUnity.ps1 — Vollautomatischer Unity Build für GustavosCompanion3D
# Aufruf: .\BuildUnity.ps1
# Voraussetzung: Unity 2022.3 LTS muss über Unity Hub installiert sein + einmalig eingeloggt sein

$ProjectPath = "D:\GHub\GustavosCompanion\UnityCompanion"
$LogFile     = "D:\GHub\GustavosCompanion\unity_build.log"
$OutputExe   = "D:\GHub\GustavosCompanion\Codebereich\GustavosCompanion.App\UnityPlayer\GustavosCompanion3D.exe"

# ── Unity.exe finden ──────────────────────────────────────────────────────
$EditorBase = "C:\Program Files\Unity\Hub\Editor"
$UnityExe   = $null

if (Test-Path $EditorBase) {
    $versions = Get-ChildItem $EditorBase -Directory | Sort-Object Name -Descending
    foreach ($v in $versions) {
        $candidate = Join-Path $v.FullName "Editor\Unity.exe"
        if (Test-Path $candidate) {
            $UnityExe = $candidate
            Write-Host "Gefunden: $UnityExe"
            break
        }
    }
}

if (-not $UnityExe) {
    Write-Error "Unity Editor nicht gefunden unter $EditorBase. Bitte Unity 2022.3 LTS über Unity Hub installieren."
    exit 1
}

# ── Schritt 1: Pakete importieren (erster Start des Projekts) ─────────────
Write-Host ""
Write-Host "=== SCHRITT 1: Paket-Import (einmalig, dauert 5-15 Min) ===" -ForegroundColor Cyan
Write-Host "Unity öffnet das Projekt, lädt UniVRM + URP herunter und kompiliert..."
Write-Host "Log: $LogFile"
Write-Host ""

$args1 = @(
    "-batchmode",
    "-nographics",
    "-projectPath", "`"$ProjectPath`"",
    "-logFile", "`"$LogFile`"",
    "-quit"
)

$proc1 = Start-Process -FilePath $UnityExe -ArgumentList $args1 -PassThru -NoNewWindow
Write-Host "Unity PID: $($proc1.Id) — warte auf Paket-Import..."

# Warte bis zu 30 Minuten
$proc1.WaitForExit(1800000) | Out-Null

if ($proc1.ExitCode -ne 0) {
    Write-Warning "Erster Unity-Start mit Exit-Code $($proc1.ExitCode) — Das kann normal sein beim ersten Import."
    Write-Host "Log-Auszug:"
    Get-Content $LogFile -Tail 20 | Write-Host
}

Write-Host "Paket-Import abgeschlossen." -ForegroundColor Green

# ── Schritt 2: Szene erstellen + Build ───────────────────────────────────
Write-Host ""
Write-Host "=== SCHRITT 2: Scene Setup + Build ===" -ForegroundColor Cyan

$args2 = @(
    "-batchmode",
    "-nographics",
    "-projectPath", "`"$ProjectPath`"",
    "-executeMethod", "BuildSetup.BuildAll",
    "-logFile", "`"$LogFile`"",
    "-quit"
)

$proc2 = Start-Process -FilePath $UnityExe -ArgumentList $args2 -PassThru -NoNewWindow
Write-Host "Unity PID: $($proc2.Id) — baue..."

# Progress-Anzeige während Build
while (-not $proc2.HasExited) {
    Start-Sleep -Seconds 10
    if (Test-Path $LogFile) {
        $last = Get-Content $LogFile -Tail 3
        Write-Host "  $($last[-1])"
    }
}

Write-Host ""
if (Test-Path $OutputExe) {
    $size = [math]::Round((Get-Item $OutputExe).Length / 1MB, 1)
    Write-Host "BUILD ERFOLGREICH: $OutputExe ($size MB)" -ForegroundColor Green
    Write-Host "Du kannst jetzt GustavosCompanion.exe starten — Unity startet automatisch." -ForegroundColor Green
} else {
    Write-Error "BUILD FEHLGESCHLAGEN. Siehe Log: $LogFile"
    Get-Content $LogFile | Select-String "error|Error|FAILED" | Select-Object -Last 20
    exit 1
}
