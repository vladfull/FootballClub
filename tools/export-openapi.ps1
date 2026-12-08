<#
.SYNOPSIS
  Експортує OpenAPI-описи сервісів у docs/api.
.DESCRIPTION
  Сервіси мають працювати в режимі Development (docker compose up). Core: http://localhost:5002, Identity: http://localhost:5001, Ticketing: http://localhost:5003.
#>
$ErrorActionPreference = 'Stop'
$out = Join-Path $PSScriptRoot '..\docs\api'
New-Item -ItemType Directory -Force $out | Out-Null
@{ core = 'http://localhost:5002/openapi/v1.json'; identity = 'http://localhost:5001/openapi/v1.json'; ticketing = 'http://localhost:5003/openapi/v1.json' }.GetEnumerator() | ForEach-Object {
    $file = Join-Path $out "$($_.Key).openapi.json"
    Invoke-WebRequest -Uri $_.Value -OutFile $file -UseBasicParsing
    Write-Host "Saved $file"
}
