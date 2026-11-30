# MonoDrop

App desktop nativo para Windows que usa [yt-dlp](https://github.com/yt-dlp/yt-dlp) e [FFmpeg](https://ffmpeg.org/) para salvar vídeo ou áudio de links compatíveis.

## Recursos

- Um ou vários links, em sequência
- Prévia de título, origem, duração e miniatura quando o yt-dlp fornece esses dados
- Modos para link único, playlist e vários links
- Vídeo original, MP4, MKV ou WEBM, com limite de resolução
- Áudio MP3, M4A, OPUS, FLAC ou WAV, com opções de qualidade
- Capa separada quando disponível, pasta de destino e padrão de nome
- Fila visual, histórico da sessão, registro de atividade e cancelamento
- Interface em preto e branco baseada na referência visual do projeto e logo fornecida pelo autor
- Preferências salvas localmente em `%LOCALAPPDATA%\MonoDrop\settings.json`

## Uso

1. Instale `yt-dlp.exe`, `ffmpeg.exe` e `ffprobe.exe` no `PATH` ou coloque-os na mesma pasta do MonoDrop. O app também procura `yt-dlp.exe` na Área de Trabalho.
2. Abra `MonoDrop.exe`, cole um link por linha, escolha as opções e clique em **Iniciar download**.
3. Use **Abrir pasta de saída** para ver os arquivos.

O app usa o yt-dlp sem configuração externa (`--ignore-config`). Sites e formatos disponíveis dependem do suporte atual do yt-dlp e da mídia. Links do Spotify para músicas, álbuns e playlists musicais não disponibilizam os arquivos de áudio via yt-dlp. Alguns serviços exigem autenticação ou bloqueiam downloads. Baixe apenas conteúdo para o qual você tem permissão.

## Desenvolvimento

Requer o SDK .NET 10 no Windows:

```powershell
dotnet build -c Release
dotnet run
```

Para gerar um executável Windows independente do runtime .NET (requer acesso ao NuGet para baixar o pacote de runtime):

```powershell
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
```

O executável gerado fica em `bin\Release\net10.0-windows\win-x64\publish\`.

O build padrão gera `bin\Release\net10.0-windows\MonoDrop.exe` e requer o .NET Desktop Runtime 10 instalado.
