param([ValidateSet('all', 'opus', 'm2m100')][string]$Model = 'all')
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    if (-not (Test-Path -LiteralPath '.venv\Scripts\python.exe')) {
        & py -3.12 -m venv .venv
        if ($LASTEXITCODE -ne 0) { throw 'Python 3.12 x64 is required.' }
    }
    & .\.venv\Scripts\python.exe -m pip install -r requirements-local.txt
    if ($LASTEXITCODE -ne 0) { throw 'Local runtime setup failed.' }
    & .\.venv\Scripts\python.exe local\install_model.py --model $Model
    if ($LASTEXITCODE -ne 0) { throw 'Model verification failed.' }
} finally { Pop-Location }
