param(
    [string]$Server = '.\SQLEXPRESS',
    [string]$Database = 'CvErp',
    [string]$Url = 'http://localhost:5088'
)

# Khởi động ứng dụng demo, chờ web sẵn sàng rồi tạo 11 SQL view.
# Dùng: powershell -ExecutionPolicy Bypass -File tools\run-demo.ps1

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$logDir = Join-Path $root 'artifacts'
New-Item -ItemType Directory -Force -Path $logDir | Out-Null
$outLog = Join-Path $logDir 'demo-app.out.log'
$errLog = Join-Path $logDir 'demo-app.err.log'

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw 'Không tìm thấy dotnet SDK 10. Cài .NET SDK 10 trước khi chạy demo.'
}

if (-not (Get-Command sqlcmd -ErrorAction SilentlyContinue)) {
    throw 'Không tìm thấy sqlcmd. Cài SQL Server Express / command line tools trước khi chạy demo.'
}

try {
    $probe = Invoke-WebRequest -Uri "$Url/Account/Login" -UseBasicParsing -TimeoutSec 2
    if ($probe.StatusCode -eq 200) {
        throw "Đã có ứng dụng chạy tại $Url. Dừng ứng dụng đó trước khi chạy script."
    }
}
catch {
    if ($_.Exception.Message -like 'Đã có ứng dụng chạy*') { throw }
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
    Write-Host "Đang khởi động ứng dụng (log: $outLog)..."
    $ready = $false
    for ($i = 0; $i -lt 120; $i++) {
        Start-Sleep -Seconds 1
        if ($process.HasExited) { break }

        try {
            $response = Invoke-WebRequest -Uri "$Url/Account/Login" -UseBasicParsing -TimeoutSec 2
            if ($response.StatusCode -eq 200) {
                $ready = $true
                break
            }
        }
        catch {
            # Ứng dụng chưa sẵn sàng.
        }
    }

    if (-not $ready) {
        Write-Host '--- 40 dòng log cuối ---'
        Get-Content $outLog -Tail 40 -ErrorAction SilentlyContinue
        Get-Content $errLog -Tail 40 -ErrorAction SilentlyContinue
        throw 'Ứng dụng không khởi động được trong 120 giây.'
    }

    & (Join-Path $root 'database\run-views.ps1') -Server $Server -Database $Database

    Write-Host ''
    Write-Host "Demo đang chạy tại: $Url"
    Write-Host 'Tài khoản: admin/Admin@123 · manager/Manager@123 · kho/Kho@123 · sanxuat/Sanxuat@123 · muahang/Muahang@123 · kinhdoanh/Kinhdoanh@123'
    Write-Host 'Cảnh báo tồn kho tự động sẽ xuất hiện ở chuông góc phải sau khoảng 8 giây.'
    Write-Host 'Nhấn Ctrl+C để dừng ứng dụng.'
    Wait-Process -Id $process.Id
}
finally {
    if ($process -and -not $process.HasExited) {
        Stop-Process -Id $process.Id -Force
    }
}
