<p align="center">
  <img src="Assets/monodrop-logo.jpg" alt="Logo do MONODROP" width="108">
</p>

<h1 align="center">MONODROP</h1>

<p align="center">Encontre, confira e salve mídia pública em poucos passos.</p>

<p align="center">
  <a href="https://github.com/nskge/MonoDrop/releases">Baixar para Windows</a> ·
  <a href="#linux-e-macos--cli">Linux e macOS</a> ·
  <a href="docs/BUILDING.md">Compilar do código-fonte</a>
</p>

<p align="center">
  <img src="docs/images/monodrop-home.png" alt="Tela inicial do MONODROP no Windows" width="960">
</p>

## Instalação

### Windows · aplicativo com interface

1. Abra a página de [Releases](https://github.com/nskge/MonoDrop/releases) e baixe **`MONODROP-Windows-x64.zip`**.
2. Clique com o botão direito no ZIP e escolha **Extrair tudo**.
3. Abra a pasta extraída e execute **`MonoDrop.exe`**.

O pacote é portátil: não exige o SDK .NET e já inclui as ferramentas necessárias. Mantenha os arquivos da pasta juntos. O aplicativo ainda não é assinado digitalmente, então o Windows pode mostrar um aviso antes da primeira execução.

### Linux e macOS · CLI

A versão de terminal oferece `info` e `download`. Instale **yt-dlp** e **FFmpeg** no `PATH` antes de usá-la. No macOS com Homebrew:

```bash
brew install yt-dlp ffmpeg
```

No Linux, use os pacotes da sua distribuição ou siga as páginas oficiais de [yt-dlp](https://github.com/yt-dlp/yt-dlp/wiki/Installation) e [FFmpeg](https://ffmpeg.org/download.html). Depois, baixe o pacote correspondente em [Releases](https://github.com/nskge/MonoDrop/releases), extraia e execute:

```bash
tar -xzf MONODROP-linux-x64.tar.gz  # troque pelo arquivo do seu sistema
chmod +x monodrop
./monodrop info "https://open.spotify.com/track/..."
./monodrop download "https://example.com/video" --out "$HOME/Downloads"
```

Pacotes da CLI: **Linux x64**, **macOS Apple Silicon** e **macOS Intel**. Os binários incluem o runtime .NET; yt-dlp e FFmpeg são instalados separadamente. A interface gráfica atual usa WPF e funciona no Windows.

## Como usar

- **Analise** um link de mídia, playlist ou álbum antes de baixar.
- **Escolha** áudio ou vídeo, formato, qualidade e pasta de saída.
- **Acompanhe** a fila, cancele ou tente novamente quando precisar.
- Em playlists, **selecione as faixas** que quer salvar.

Na CLI, veja todos os comandos com `./monodrop --help`. Para salvar só áudio, use `--audio` ou `--format mp3`:

```bash
./monodrop download "https://example.com/video" --audio --format mp3
```

## Fontes e limites

O MONODROP usa [yt-dlp](https://github.com/yt-dlp/yt-dlp) para mídias públicas compatíveis. Links públicos de faixas, álbuns e playlists do Spotify são identificados pelos metadados da página pública; o áudio é buscado no YouTube. **Ele não é extraído do Spotify**, e a busca automática pode encontrar outra versão da música. Playlists extensas podem aparecer parcialmente.

Conteúdo privado ou que exige login não é suportado. Use o aplicativo apenas para mídia que você tem autorização para acessar e salvar. Converter um arquivo para bitrate maior ou FLAC não melhora a qualidade da gravação original.

## Privacidade e projeto

O app não tem telemetria. Preferências ficam no dispositivo; histórico da interface dura apenas a sessão. Leia as [notas de privacidade](PRIVACY.md) e as [instruções de compilação](docs/BUILDING.md).

Este projeto ainda está em desenvolvimento. O texto completo da licença planejada precisa ser adicionado antes de uma distribuição pública; por enquanto, o repositório e seus pacotes permanecem privados.
