param(
    [string]$Server = '.\SQLEXPRESS',
    [string]$Database = 'CvErp',
    [string]$OutputDir = (Join-Path (Split-Path -Parent $PSScriptRoot) 'backups')
)

# Sao lưu database demo trước khi thử nghiệm.
# Dùng: powershell -ExecutionPolicy Bypass -File tools\backup-db.ps1

$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null

$stamp = Get-Date -Format 'yyyyMMdd_HHmmss'
$backupPath = Join-Path $OutputDir "$($Database)_$stamp.bak"

Write-Host "Đang backup $Database -> $backupPath ..."
sqlcmd -S $Server -E -C -b -Q "BACKUP DATABASE [$Database] TO DISK = N'$backupPath' WITH INIT, STATS = 10"

if ($LASTEXITCODE -ne 0) {
    throw "Backup thất bại (sqlcmd exit code $LASTEXITCODE)."
}

Write-Host "Đã backup: $backupPath"
Write-Host 'Lưu ý: file .bak nằm ngoài git (thư mục backups/ đã gitignore).'
