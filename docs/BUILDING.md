# Compilar o MONODROP

## Windows · interface gráfica

Requer Windows, SDK .NET 10, yt-dlp e FFmpeg para downloads reais.

```powershell
dotnet build MonoDrop.csproj -c Release
dotnet run --project MonoDrop.csproj -c Release
```

Para gerar um instalador no Windows, instale Inno Setup 6 e execute:

```powershell
.\installer\prepare-runtime.ps1
.\installer\build-installer.ps1
```

O script baixa ferramentas de versões fixas, confere os hashes SHA-256 e grava o resultado em `artifacts/installer/`. Use `-FrameworkDependent` no segundo comando se quiser um instalador que dependa do .NET Desktop Runtime já instalado.

## Linux, macOS e Windows · CLI

```bash
dotnet build cli/MonoDrop.Cli.csproj -c Release
dotnet run --project cli/MonoDrop.Cli.csproj -c Release -- --help
```

Para publicar um binário independente do runtime, use `dotnet publish cli/MonoDrop.Cli.csproj -c Release -r linux-x64 --self-contained true -p:PublishSingleFile=true`; substitua o runtime por `osx-arm64`, `osx-x64` ou `win-x64` conforme necessário. Os downloads continuam exigindo yt-dlp e FFmpeg no `PATH`.

## Verificações

```powershell
dotnet run --project checks/Checks.csproj -c Release
dotnet run --project checks/visual/VisualCheck.csproj -c Release
```

As capturas visuais usam dados locais de exemplo e não verificam downloads de serviços externos.
