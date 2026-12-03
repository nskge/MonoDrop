using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;

namespace MonoDrop;

public static class Localization
{
    public const string English = "en";
    public const string BrazilianPortuguese = "pt-BR";

    private static readonly Dictionary<string, string> PortugueseToEnglish = new(StringComparer.Ordinal)
    {
        ["Fila de downloads"] = "Download queue", ["Início"] = "Home", ["Histórico"] = "History",
        ["Configurações"] = "Settings", ["Sua próxima faixa."] = "Your next track.", ["Seu próximo vídeo."] = "Your next video.",
        ["Encontre, escolha e salve."] = "Find, choose, and save.", ["LINK DA MÍDIA"] = "MEDIA LINK",
        ["Cole um link aqui..."] = "Paste a link here...", ["COLAR"] = "PASTE", ["Colar link da área de transferência"] = "Paste from clipboard",
        ["Limpar link"] = "Clear link", ["Analisar"] = "Analyze", ["Analisando"] = "Analyzing", ["Cancelar"] = "Cancel",
        ["Cancelar análise"] = "Cancel analysis", ["Um link por vez. A análise não inicia o download."] = "One link at a time. Analyzing never starts a download.",
        ["O que vamos salvar?"] = "What are you saving?", ["Cole uma música, vídeo ou playlist para ver detalhes antes de baixar."] = "Paste a track, video, or playlist to review it before downloading.",
        ["Pronto para analisar"] = "Ready to analyze", ["Sua mídia aparece aqui"] = "Your media will appear here",
        ["Cole um link para começar"] = "Paste a link to get started", ["Metadados e formatos serão identificados"] = "Metadata and available formats will appear here",
        ["Abrir origem"] = "Open source", ["Abrir mídia original no navegador"] = "Open the source in your browser",
        ["Áudio"] = "Audio", ["Vídeo"] = "Video", ["Formato"] = "Format", ["Qualidade de conversão / limite"] = "Conversion quality / resolution limit",
        ["Baixar capa separada"] = "Save cover art separately", ["Baixar música"] = "Download audio", ["Baixar vídeo"] = "Download video",
        ["Confirme o download com as opções atuais"] = "Download with the current options", ["Faixas da playlist"] = "Playlist tracks",
        ["Pesquisar faixa na playlist"] = "Search playlist tracks", ["Selecionar todas"] = "Select all", ["Selecionar todas as faixas disponíveis"] = "Select all available tracks",
        ["Desmarcar todas as faixas"] = "Deselect all tracks", ["Limpar seleção"] = "Clear selection", ["Alternar grid ou lista"] = "Toggle grid or list",
        ["Mostrar mais faixas"] = "Show more tracks", ["Baixar selecionadas"] = "Download selected", ["Baixar todas"] = "Download all",
        ["PASTA DE SAÍDA"] = "OUTPUT FOLDER", ["Pasta de saída"] = "Output folder", ["Alterar"] = "Change", ["Abrir pasta de saída"] = "Open output folder",
        ["Downloads (0)"] = "Downloads (0)", ["Limpar concluídos"] = "Clear completed", ["Fila vazia"] = "Queue is empty",
        ["  /  Seus downloads aparecem aqui."] = "  /  Your downloads will appear here.", ["Pronto"] = "Ready",
        ["Progresso real, estado e arquivos salvos."] = "Progress, status, and saved files.", ["Abrir pasta"] = "Open folder", ["Cancelar atual"] = "Cancel current",
        ["Nenhum download na fila"] = "No downloads in the queue", ["Analise uma mídia em Início para começar."] = "Analyze media from Home to get started.",
        ["Logs técnicos"] = "Technical log", ["Resultados desta sessão; nada é enviado a servidores."] = "This session's results. Nothing is sent to MONODROP servers.",
        ["Nenhuma atividade ainda"] = "No activity yet", ["Os resultados desta sessão aparecem aqui."] = "This session's results will appear here.",
        ["Preferências locais de saída e nomenclatura."] = "Local output and filename preferences.", ["Escolher pasta"] = "Choose folder",
        ["Nome dos arquivos"] = "File naming", ["Ondas em movimento"] = "Animated sound waves", ["Desativa o efeito ambiental sem afetar os downloads"] = "Turn off the ambient background effect",
        ["A qualidade de conversão não aumenta a fidelidade da origem."] = "Conversion quality cannot improve the source's original fidelity.",
        ["Selecionar faixa"] = "Select track", ["Baixar somente esta faixa"] = "Download this track", ["Baixar"] = "Download",
        ["Abrir arquivo"] = "Open file", ["Tentar novamente"] = "Try again", ["Excluir arquivo baixado"] = "Delete downloaded file",
        ["Minimizar"] = "Minimize", ["Maximizar"] = "Maximize", ["Fechar"] = "Close", ["Recolher ou expandir barra lateral"] = "Collapse or expand sidebar",
        ["WORKSPACE"] = "WORKSPACE", ["Original"] = "Original",
        ["Melhor disponível"] = "Best available", ["Melhor"] = "Best", ["Título"] = "Title", ["Canal - título"] = "Channel - title", ["Título [ID]"] = "Title [ID]",
        ["As configurações locais não puderam ser lidas; padrões seguros foram carregados."] = "Local settings could not be read. Defaults were loaded.",
        ["Não foi possível salvar as configurações locais."] = "Local settings could not be saved.", ["Metadados em formato inesperado."] = "The media metadata has an unexpected format.",
        ["Faixa indisponível para download individual"] = "This track is unavailable for individual download", ["Faixa sem título"] = "Untitled track",
        ["Identificando faixa…"] = "Identifying track…", ["Artista não informado"] = "Unknown artist", ["Playlist sem título"] = "Untitled playlist",
        ["Mídia sem título"] = "Untitled media", ["Autor não informado"] = "Unknown uploader", ["duração não informada"] = "duration unavailable",
        ["na origem"] = "at source", ["Aguardando"] = "Waiting", ["Baixando"] = "Downloading", ["Convertendo"] = "Converting",
        ["Finalizando"] = "Finalizing", ["Concluído"] = "Completed", ["Arquivo excluído"] = "File deleted", ["Cancelado"] = "Canceled", ["Falhou"] = "Failed",
        ["Analise e revise o conteúdo antes de baixar."] = "Analyze and review the media before downloading.", ["Cole um link válido."] = "Enter a valid link.",
        ["Selecione ao menos uma faixa disponível."] = "Select at least one available track.", ["Cole pelo menos um link."] = "Paste a link.",
        ["Limite de 500 links por lote."] = "The batch limit is 500 links.", ["Escolha uma pasta de saída com caminho absoluto."] = "Choose an output folder with an absolute path.",
        ["O destino é um arquivo, não uma pasta."] = "The output path points to a file, not a folder.", ["Formato inválido."] = "Invalid format.",
        ["Qualidade inválida."] = "Invalid quality.", ["Padrão de nome inválido."] = "Invalid filename style.",
        ["Playlist identificada; escolha as faixas."] = "Playlist identified. Choose tracks to download.", ["Mídia identificada; revise as opções."] = "Media identified. Review the options.",
        ["Álbum identificado"] = "Album identified", ["Set identificado"] = "Set identified", ["Playlist identificada"] = "Playlist identified",
        ["Vídeo identificado"] = "Video identified", ["Música identificada"] = "Audio identified",
        ["O Spotify limitou a lista pública; apenas as faixas exibidas podem ser selecionadas."] = "Spotify limited the public listing. Only displayed tracks can be selected.",
        ["A lista excede 2.000 itens; esta análise mostra os primeiros 2.000."] = "The list exceeds 2,000 items. Only the first 2,000 are shown.",
        ["Não foi possível carregar a capa: "] = "Could not load cover art: ", ["Não foi possível carregar uma miniatura: "] = "Could not load a thumbnail: ",
        ["Metadados de uma faixa indisponíveis: "] = "Track metadata unavailable: ", ["Título indisponível"] = "Title unavailable",
        ["A lista mostra os primeiros 2.000 itens. "] = "Showing the first 2,000 items. ", ["Identificando detalhes de "] = "Loading details for ",
        [" faixa(s) em segundo plano…"] = " track(s) in the background…", [" de "] = " of ", [" selecionadas"] = " selected",
        ["Não foi possível ler a área de transferência."] = "Could not read the clipboard.", ["Cole apenas um link por vez."] = "Paste one link at a time.",
        ["yt-dlp.exe não encontrado ao lado do app ou no PATH."] = "yt-dlp.exe was not found next to the app or on PATH.",
        ["Identificação automática em andamento"] = "Auto-detection in progress", ["Identificando conteúdo"] = "Identifying media",
        ["Buscando metadados; o download ainda não começou."] = "Fetching metadata. The download has not started.", ["Analisando..."] = "Analyzing...",
        ["Análise cancelada"] = "Analysis canceled", ["Você pode tentar novamente quando quiser."] = "You can try again at any time.",
        ["Falha na análise"] = "Analysis failed", ["Não foi possível identificar"] = "Could not identify media",
        ["Verifique o endereço ou tente novamente."] = "Check the link and try again.", ["Verifique o link"] = "Check the link",
        ["Analisando links"] = "Analyzing links", ["Análise falhou"] = "Analysis failed", ["Identificar conteúdo"] = "Identify media",
        ["Não foi possível ler os metadados públicos do Spotify. Verifique se o link está disponível."] = "Could not read public Spotify metadata. Check that the link is available.",
        ["Não foi possível identificar esta mídia. Verifique o link, a conexão e se o conteúdo está disponível publicamente."] = "Could not identify this media. Check the link, your connection, and public availability.",
        ["Esta mídia exige autenticação ou não está disponível publicamente. O MONODROP só acessa conteúdo sem login."] = "This media requires sign-in or is not publicly available. MONODROP only accesses public content.",
        ["Download adicionado à fila"] = "Download added to queue", ["downloads adicionados à fila"] = "downloads added to queue",
        ["Baixado: "] = "Downloaded: ", ["Não encontrei o caminho do arquivo; abra a pasta de saída para conferir"] = "File path not found. Check the output folder.",
        ["O arquivo não está mais na pasta de saída"] = "The file is no longer in the output folder", ["Excluir o arquivo baixado?\n\n"] = "Delete the downloaded file?\n\n",
        ["Arquivo excluído: "] = "File deleted: ", ["Escolha a pasta de saída"] = "Choose the output folder", ["Escolha uma pasta"] = "Choose a folder",
        ["FFmpeg e ffprobe não encontrados."] = "FFmpeg and ffprobe were not found.", ["yt-dlp.exe não encontrado."] = "yt-dlp.exe was not found.",
        ["Idioma"] = "Language", ["Cole o link de uma playlist, álbum ou set..."] = "Paste a playlist, album, or set link...",
        ["A análise não inicia o download."] = "Analysis does not start the download.", ["A lista será identificada antes de qualquer download."] = "The playlist will be analyzed before any download.",
        ["Escolha uma pasta de saída válida."] = "Choose a valid output folder.", ["O MONODROP não baixa áudio do Spotify. Abra a faixa no Spotify ou cole um link de uma fonte compatível."] = "Spotify links are not supported in this build. Use a supported public media link.",
        ["{0} faixas encontradas"] = "{0} tracks found", ["{0} download(s) adicionado(s) à fila"] = "{0} download(s) added to the queue",
        ["{0} downloads adicionados à fila"] = "{0} downloads added to the queue", ["{0} de {1} selecionadas"] = "{0} of {1} selected",
        ["Downloads ({0})"] = "Downloads ({0})", ["Baixado: {0}"] = "Downloaded: {0}", ["Arquivo excluído: {0}"] = "File deleted: {0}",
        ["Excluir o arquivo baixado?\n\n{0}"] = "Delete this downloaded file?\n\n{0}",
        ["O yt-dlp terminou com código {0}."] = "yt-dlp exited with code {0}.", ["O MONODROP não conseguiu analisar o link."] = "MONODROP could not analyze this link.",
        ["O Spotify limitou a lista pública. "] = "Spotify limited the public listing. ",
        ["O yt-dlp terminou com código "] = "yt-dlp exited with code ",
        ["Identificar faixas do set"] = "Identify set tracks", ["Encontrar músicas neste vídeo ou set"] = "Find songs inside this video or set",
        ["Fechar"] = "Close", ["Ler metadados"] = "Read metadata", ["Consultar comentários"] = "Check comments",
        ["Copiar tracklist"] = "Copy tracklist", ["Exportar TXT / CSV"] = "Export TXT / CSV",
        ["Fontes: capítulos, descrição, comentários e reconhecimento opcional por áudio. Os resultados podem estar incompletos."] = "Sources: chapters, description, comments, and optional audio recognition. Results can be incomplete.",
        ["Reconhecimento de áudio · AudD"] = "Audio recognition · AudD", ["Token do AudD apenas para esta sessão"] = "AudD token for this session only",
        ["Analisar set"] = "Scan set", ["Reanalisar maior lacuna"] = "Rescan largest gap", ["Linha do tempo do set"] = "Set timeline",
        ["Claro = identificado · Escuro = desconhecido. A cobertura é uma estimativa com base nos intervalos conhecidos."] = "Light = identified · Dark = unknown. Coverage is an estimate from known time ranges.",
        ["Faixas · horário, origem, confiança"] = "Tracks · time, source, confidence", ["Revisar faixa"] = "Review track",
        ["Horário (mm:ss ou hh:mm:ss)"] = "Time (mm:ss or hh:mm:ss)", ["Artista"] = "Artist", ["Título"] = "Title",
        ["Salvar faixa"] = "Save track", ["Adicionar nova"] = "Add new", ["Remover"] = "Remove", ["Ouvir no horário"] = "Listen at timestamp",
        ["Capítulos"] = "Chapters", ["Descrição"] = "Description", ["Comentários"] = "Comments", ["Áudio AudD"] = "AudD audio",
        ["Revisão manual"] = "Manual review", ["Alta"] = "High", ["Média"] = "Medium", ["Baixa"] = "Low",
        ["Revisada manualmente"] = "Manually reviewed", ["Duração indisponível"] = "Duration unavailable",
        ["Cerca de {0} de {1} identificados"] = "About {0} of {1} identified", ["{0} sugestões da comunidade encontradas"] = "{0} community suggestions found", ["{0} resultados de áudio encontrados"] = "{0} audio matches found",
        ["Lendo capítulos e descrição..."] = "Reading chapters and description...", ["Consultando comentários..."] = "Checking comments...",
        ["Reconhecendo áudio com AudD..."] = "Recognizing audio with AudD...", ["Cancelado"] = "Canceled",
        ["Nenhuma lacuna grande o suficiente para reanalisar."] = "No gap large enough to rescan.", ["Informe primeiro seu token do AudD."] = "Enter your AudD token first.",
        ["Leia os metadados para determinar a duração do set."] = "Read metadata to determine the set duration first.",
        ["Enviar este link público ao AudD? Até {0} trechos de áudio podem ser cobrados. Seu token é usado apenas nesta sessão."] = "Send this public link to AudD? Up to {0} audio chunks may be billed. Your token is used only for this session.",
        ["Link público enviado apenas após confirmação. Análise inicial: até {0} trechos; reanálise de lacuna: 1 trecho. O AudD pode cobrar por trecho."] = "Public link sent only after confirmation. Initial scan: up to {0} chunks; a gap rescan: 1 chunk. AudD may charge per chunk.",
        ["Leia os metadados para estimar o uso de áudio. O AudD exige um token pessoal."] = "Read metadata for an audio usage estimate. AudD requires a personal token.",
        ["Identificado"] = "Identified", ["Desconhecido"] = "Unknown", ["Selecione uma faixa ou adicione uma nova."] = "Select a track or add a new one.",
        ["Informe um horário e um título válidos."] = "Enter a valid time and title.", ["Tracklist copiada."] = "Tracklist copied.",
        ["Área de transferência indisponível."] = "Clipboard unavailable.", ["Tracklist exportada."] = "Tracklist exported.",
        ["Não foi possível salvar esta tracklist localmente."] = "Could not save this tracklist locally.",
        ["Revisar"] = "Review", ["Nenhuma lacuna sem mapeamento."] = "No unmapped gaps.", ["Intervalos desconhecidos"] = "Unknown intervals",
        ["Cerca de {0} de {1} mapeados"] = "About {0} of {1} mapped",
        ["Nenhuma tracklist nos metadados. Consultando comentários..."] = "No metadata tracklist. Checking comments...",
        ["Nenhuma faixa encontrada. Tente reconhecimento por áudio ou adicione faixas manualmente."] = "No tracks found. Try audio recognition or add tracks manually.",
        ["Nenhum comentário com horários encontrado. Tente reconhecimento por áudio ou adicione faixas manualmente."] = "No timestamped comments found. Try audio recognition or add tracks manually.",
        ["Comentários indisponíveis. Tente reconhecimento por áudio ou adicione faixas manualmente."] = "Comments unavailable. Try audio recognition or add tracks manually.",
        ["O serviço excedeu o tempo limite."] = "Service timed out.", ["Limite de faixas atingido."] = "Track limit reached.",
        ["Capítulos dos metadados"] = "Metadata chapters",
        ["A análise de áudio é limitada a sets de 12 horas. Tracklists em texto continuam disponíveis."] = "Audio scan is limited to sets of 12 hours. Text tracklists remain available."
    };

    private static readonly Dictionary<string, string> EnglishToPortuguese = PortugueseToEnglish
        .GroupBy(pair => pair.Value, StringComparer.Ordinal)
        .ToDictionary(group => group.Key, group => group.First().Key, StringComparer.Ordinal);
    private static readonly ConditionalWeakTable<DependencyObject, HashSet<DependencyProperty>> Observed = new();
    private static string _language = English;

    public static string CurrentLanguage => _language;
    public static CultureInfo CurrentCulture => _language == BrazilianPortuguese ? CultureInfo.GetCultureInfo("pt-BR") : CultureInfo.GetCultureInfo("en-US");

    public static void SetLanguage(string? language) => _language = language == BrazilianPortuguese ? BrazilianPortuguese : English;

    public static string Translate(string value)
    {
        if (_language == BrazilianPortuguese)
        {
            if (EnglishToPortuguese.TryGetValue(value, out var portuguese)) return portuguese;
            foreach (var pair in EnglishToPortuguese.Where(pair => pair.Key.EndsWith(' ') && value.StartsWith(pair.Key, StringComparison.Ordinal)))
                return pair.Value + value[pair.Key.Length..];
            return value;
        }
        if (PortugueseToEnglish.TryGetValue(value, out var english)) return english;
        foreach (var pair in PortugueseToEnglish.Where(pair => pair.Key.EndsWith(' ') && value.StartsWith(pair.Key, StringComparison.Ordinal)))
            return pair.Value + value[pair.Key.Length..];
        return value;
    }

    public static string Format(string template, params object?[] values) => string.Format(CurrentCulture, Translate(template), values);

    public static void Attach(FrameworkElement root) => Apply(root);

    public static void Apply(FrameworkElement root)
    {
        var visited = new HashSet<DependencyObject>();
        Visit(root, visited);
    }

    private static void Visit(DependencyObject element, HashSet<DependencyObject> visited)
    {
        if (!visited.Add(element)) return;
        if (element is TextBlock textBlock) ObserveAndTranslate(textBlock, TextBlock.TextProperty);
        if (element is ContentControl contentControl) ObserveAndTranslate(contentControl, ContentControl.ContentProperty);
        if (element is FrameworkElement frameworkElement)
        {
            ObserveAndTranslate(frameworkElement, ToolTipService.ToolTipProperty);
            frameworkElement.Loaded -= Loaded;
            frameworkElement.Loaded += Loaded;
        }

        foreach (var child in LogicalTreeHelper.GetChildren(element).OfType<DependencyObject>()) Visit(child, visited);
        if (element is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D)
            for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(element); i++)
                Visit(System.Windows.Media.VisualTreeHelper.GetChild(element, i), visited);
    }

    private static void Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element) Apply(element);
    }

    private static void ObserveAndTranslate(DependencyObject target, DependencyProperty property)
    {
        var properties = Observed.GetOrCreateValue(target);
        if (properties.Add(property))
        {
            DependencyPropertyDescriptor.FromProperty(property, target.GetType())?.AddValueChanged(target, (_, _) => TranslateProperty(target, property));
        }
        TranslateProperty(target, property);
    }

    private static void TranslateProperty(DependencyObject target, DependencyProperty property)
    {
        if (target.GetValue(property) is not string current) return;
        var translated = Translate(current);
        if (!string.Equals(current, translated, StringComparison.Ordinal)) target.SetCurrentValue(property, translated);
    }
}

public sealed class LocalizedTextConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is string text ? Localization.Translate(text) : value;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
