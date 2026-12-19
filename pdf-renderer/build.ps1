$ErrorActionPreference="Stop"
$framework=Join-Path $env:WINDIR "Microsoft.NET/Framework64/v4.0.30319"
$metadata=Join-Path $env:WINDIR "System32/WinMetadata"
$references=@("Windows.Foundation","Windows.Storage","Windows.Data","Windows.Graphics","Windows.UI") | ForEach-Object {"/reference:$metadata\$_.winmd"}
& "$framework/csc.exe" /nologo /target:exe /platform:x64 /optimize+ "/out:$PSScriptRoot\..\native\PdfPreview.exe" "/reference:$framework\System.Runtime.WindowsRuntime.dll" "/reference:$framework\System.Runtime.dll" $references "$PSScriptRoot\Renderer.cs"
exit $LASTEXITCODE

