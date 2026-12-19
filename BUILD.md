# Build FreeDVPix

Use an x64 Windows machine with the .NET 8 SDK. The included lib and native folders contain NAudio 2.2.1 and the Windows UCRT64 Codec 2 1.2.0 binary with its native runtime dependencies. The desktop project embeds the native files in the executable.

```powershell
dotnet publish FreeDVPix.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o portable
```

For the optional local FTP, radio simulator and modem tests, run the following with Node.js installed. Use an unused test directory. The fixture uses the loopback interface.

```powershell
node ftp-test.cjs (Resolve-Path portable/FreeDVPix.exe) (Join-Path $PWD bench-results)
```

The build uses the Microsoft .NET 8 WindowsDesktop runtime and Windows x64 runtime packs. Rebuilding the receiver with another version of Codec 2 requires a compatible DATAC1 ABI and a repeat of the waveform tests.



The included PdfPreview.exe renders page one using the Windows PDF API. To rebuild the helper on Windows, run pdf-renderer\build.ps1 before publishing.
