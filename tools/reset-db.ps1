param(
    [string]$Server = '.\SQLEXPRESS',
    [string]$Database = 'CvErp',
    [string]$Url = 'http://localhost:5089',
    [switch]$Force
)

# Xóa database demo, để ứng dụng tạo lại + seed + tạo 15 view.
# Dùng: powershell -ExecutionPolicy Bypass -File tools\reset-db.ps1 -Force
# CẢNH BÁO: toàn bộ dữ liệu hiện có trong database sẽ mất.

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$logDir = Join-Path $root 'artifacts'
New-Item -ItemType Directory -Force -Path $logDir | Out-Null
$outLog = Join-Path $logDir 'reset-db.out.log'
$errLog = Join-Path $logDir 'reset-db.err.log'

if (-not $Force) {
    $answer = Read-Host "Xóa database '$Database' và tạo lại từ seed? Gõ 'yes' để tiếp tục"
    if ($answer -ne 'yes') {
        Write-Host 'Đã hủy.'
        exit 0
    }
}

Write-Host "Đang xóa database $Database ..."
sqlcmd -S $Server -E -C -b -Q "IF DB_ID('$Database') IS NOT NULL BEGIN ALTER DATABASE [$Database] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [$Database]; END"
if ($LASTEXITCODE -ne 0) {
    throw "Không xóa được database (sqlcmd exit code $LASTEXITCODE)."
}

$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:ConnectionStrings__Default = "Server=$Server;Database=$Database;Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=true"

$process = Start-Process -FilePath 'dotnet' -ArgumentList @(
    'run',
    '--project', (Join-Path $root 'src\CvErp.Web'),
    '--no-launch-profile',
    '--urls', $Url
) -WorkingDirectory $root -RedirectStandardOutput $outLog -RedirectStandardError $errLog -PassThru -WindowStyle Hidden

try {
    Write-Host 'Đang tạo database + seed dữ liệu (log: artifacts/reset-db.out.log)...'
    $seeded = $false
    for ($i = 0; $i -lt 180; $i++) {
        Start-Sleep -Seconds 1
        if ($process.HasExited) { break }

        $raw = & sqlcmd -S $Server -E -C -d master -h -1 -W -Q "SET NOCOUNT ON; SELECT CASE WHEN (SELECT COUNT(*) FROM [$Database].dbo.Items) >= 20 AND (SELECT COUNT(*) FROM [$Database].dbo.ProductionOrders) >= 120 AND (SELECT COUNT(*) FROM [$Database].dbo.SalesOrders) >= 120 AND (SELECT COUNT(DISTINCT CONCAT(YEAR(TransactionDate), '-', MONTH(TransactionDate))) FROM [$Database].dbo.InventoryTransactions) >= 24 AND EXISTS (SELECT 1 FROM [$Database].dbo.AuditLogs) THEN 1 ELSE 0 END;" 2>&1
        $readyText = @($raw) | Where-Object { $_ -match '^\s*[01]\s*$' } | Select-Object -Last 1
        if ($LASTEXITCODE -eq 0 -and $readyText -eq '1') {
            $seeded = $true
            break
        }
    }

    if (-not $seeded) {
        Write-Host '--- 40 dòng log cuối ---'
        Get-Content $outLog -Tail 40 -ErrorAction SilentlyContinue
        Get-Content $errLog -Tail 40 -ErrorAction SilentlyContinue
        throw 'Seed không hoàn tất trong 180 giây.'
    }

    & (Join-Path $root 'database\run-views.ps1') -Server $Server -Database $Database

    # 3.1: nếu Python + dependencies sẵn sàng thì chạy dự báo luôn để trang
    # /Reports/Forecast có dữ liệu ngay sau khi reset. Thiếu Python thì bỏ qua,
    # không làm hỏng bước reset.
    $python = Get-Command python -ErrorAction SilentlyContinue
    if ($python) {
        & python -c "import pandas, statsmodels, pyodbc" 2>&1 | Out-Null
        if ($LASTEXITCODE -eq 0) {
            Write-Host 'Đang chạy dự báo SARIMA ...'
            & python (Join-Path $root 'analytics\forecast.py') --server $Server --database $Database --output (Join-Path $logDir 'forecast-reset.csv')
            if ($LASTEXITCODE -ne 0) {
                Write-Warning 'Dự báo SARIMA lỗi; bỏ qua. Chạy tay: python analytics\forecast.py'
            }
        }
        else {
            Write-Host 'Bỏ qua dự báo: chưa cài Python packages (pip install -r analytics\requirements.txt).'
        }
    }
    else {
        Write-Host 'Bỏ qua dự báo: không tìm thấy python.'
    }

    $items = sqlcmd -S $Server -E -C -d $Database -h -1 -W -Q "SET NOCOUNT ON; SELECT COUNT(*) FROM dbo.Items;"
    $orders = sqlcmd -S $Server -E -C -d $Database -h -1 -W -Q "SET NOCOUNT ON; SELECT COUNT(*) FROM dbo.ProductionOrders;"

    Write-Host ''
    Write-Host "Đã tạo lại database ${Database}: $items vật tư, $orders lệnh sản xuất, 15 view."
    Write-Host 'Chạy demo bằng: powershell -ExecutionPolicy Bypass -File tools\run-demo.ps1'
}
finally {
    if ($process -and -not $process.HasExited) {
        Stop-Process -Id $process.Id -Force
    }
}
