# Независимая сверка контрольных цифр кейса Olist без Power BI (C# через Add-Type, Python не нужен).
# Запуск из PowerShell:  powershell -ExecutionPolicy Bypass -File scripts\verify_control_numbers.ps1
# Параметр -Insights дополнительно печатает цифры для выводов (месяцы, категории, штаты, корзины опоздания).
param([switch]$Insights)
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$raw  = Join-Path (Split-Path -Parent $here) 'data\raw'
$code = (Get-Content (Join-Path $here 'OlistCheck.cs') -Raw -Encoding UTF8) + "`n" +
        ((Get-Content (Join-Path $here 'OlistInsights.cs') -Raw -Encoding UTF8) -replace '(?m)^using [^\r\n]+\r?\n', '')
Add-Type -TypeDefinition $code -ReferencedAssemblies System.Core
[Console]::OutputEncoding = [Text.Encoding]::UTF8
[OlistCheck]::Run($raw)
if ($Insights) { [OlistInsights]::Run($raw) }
