param([ValidateSet('all', 'opus', 'm2m100', 'ocr')][string]$Model = 'all')
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    if (-not (Test-Path -LiteralPath '.venv\Scripts\python.exe')) {
        & py -3.12 -m venv .venv
        if ($LASTEXITCODE -ne 0) { throw 'Python 3.12 x64 is required.' }
    }
    if ($Model -eq 'ocr') {
        & .\.venv\Scripts\python.exe -m pip install rapidocr==3.10.0 onnxruntime==1.26.0
        if ($LASTEXITCODE -ne 0) { throw 'Local OCR runtime setup failed.' }
        & .\.venv\Scripts\python.exe local\install_ocr.py
        if ($LASTEXITCODE -ne 0) { throw 'OCR model verification failed.' }
        return
    }
    & .\.venv\Scripts\python.exe -m pip install -r requirements-local.txt
    if ($LASTEXITCODE -ne 0) { throw 'Local runtime setup failed.' }
    & .\.venv\Scripts\python.exe local\install_model.py --model $Model
    if ($LASTEXITCODE -ne 0) { throw 'Model verification failed.' }
} finally { Pop-Location }
