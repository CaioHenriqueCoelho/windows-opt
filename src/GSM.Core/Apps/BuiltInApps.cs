using System.Text.Json;
using System.Text.RegularExpressions;
using GSM.Core.Execution;
using GSM.Core.Tweaks;

namespace GSM.Core.Apps;

public enum AppAdvice { SafeToRemove, RemoveIfUnused, KeepForGaming, Unclassified }

public sealed record AppxPackage(string Name, string FullName, string FamilyName, string Version, string InstallLocation, string SignatureKind);

/// <summary>A known Windows app. <see cref="Name"/> is the package name; a trailing "*" matches a prefix (e.g. promos).</summary>
public sealed record BuiltInApp(string Name, string FriendlyName, AppAdvice Advice, string Description)
{
    public bool Matches(string packageName) => Name.EndsWith('*')
        ? packageName.StartsWith(Name[..^1], StringComparison.OrdinalIgnoreCase)
        : packageName.Equals(Name, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Curated list of Windows/Store apps and how safe it is to remove each one. Anything that other apps,
/// games or Windows depend on (Store, App Installer/WinGet, codecs, runtimes, driver panels) is never offered.
/// </summary>
public static class BuiltInAppCatalog
{
    public static IReadOnlyList<BuiltInApp> Apps { get; } =
    [
        // Pode remover
        new("Microsoft.BingNews", "Notícias", AppAdvice.SafeToRemove, "Feed de notícias do Bing."),
        new("Microsoft.BingWeather", "Clima", AppAdvice.SafeToRemove, "Previsão do tempo do Bing."),
        new("Microsoft.BingSearch", "Pesquisa Bing", AppAdvice.SafeToRemove, "Integração da pesquisa do Bing. A pesquisa do Windows continua funcionando."),
        new("Microsoft.GetHelp", "Obter Ajuda", AppAdvice.SafeToRemove, "App de suporte da Microsoft."),
        new("Microsoft.Getstarted", "Dicas", AppAdvice.SafeToRemove, "Dicas e tutoriais do Windows."),
        new("Microsoft.MicrosoftSolitaireCollection", "Microsoft Solitaire Collection", AppAdvice.SafeToRemove, "Jogos de cartas com anúncios."),
        new("Microsoft.MicrosoftOfficeHub", "Microsoft 365 (Office)", AppAdvice.SafeToRemove, "Atalho/hub do Office; não remove o Office instalado."),
        new("Microsoft.Microsoft3DViewer", "Visualizador 3D", AppAdvice.SafeToRemove, "Visualizador de modelos 3D."),
        new("Microsoft.MSPaint", "Paint 3D", AppAdvice.SafeToRemove, "Paint 3D (o Paint clássico não é afetado)."),
        new("Microsoft.Print3D", "Print 3D", AppAdvice.SafeToRemove, "Impressão 3D."),
        new("Microsoft.MixedReality.Portal", "Portal de Realidade Misturada", AppAdvice.SafeToRemove, "Só é usado com headsets Windows Mixed Reality (descontinuados)."),
        new("Microsoft.People", "Pessoas", AppAdvice.SafeToRemove, "Contatos."),
        new("Microsoft.SkypeApp", "Skype", AppAdvice.SafeToRemove, "O Skype foi descontinuado pela Microsoft em 2025."),
        new("Microsoft.WindowsFeedbackHub", "Hub de Comentários", AppAdvice.SafeToRemove, "Envio de feedback para a Microsoft."),
        new("Microsoft.WindowsMaps", "Mapas", AppAdvice.SafeToRemove, "Mapas offline do Windows."),
        new("Microsoft.ZuneVideo", "Filmes e TV", AppAdvice.SafeToRemove, "Player de vídeo da loja. Outros players continuam funcionando."),
        new("Microsoft.Wallet", "Carteira", AppAdvice.SafeToRemove, "Microsoft Wallet (descontinuado)."),
        new("Microsoft.Messaging", "Mensagens", AppAdvice.SafeToRemove, "App de mensagens antigo."),
        new("Microsoft.OneConnect", "Planos Móveis", AppAdvice.SafeToRemove, "Planos de dados móveis."),
        new("Microsoft.549981C3F5F10", "Cortana", AppAdvice.SafeToRemove, "Cortana (descontinuada)."),
        new("Microsoft.XboxApp", "Xbox Console Companion", AppAdvice.SafeToRemove, "App antigo de console Xbox; não é o app Xbox atual e não é usado por jogos de PC."),
        new("Microsoft.XboxSpeechToTextOverlay", "Xbox: fala para texto", AppAdvice.SafeToRemove, "Transcrição de chat de voz do Xbox."),
        new("Clipchamp.Clipchamp", "Clipchamp", AppAdvice.SafeToRemove, "Editor de vídeo."),
        new("Microsoft.PowerAutomateDesktop", "Power Automate", AppAdvice.SafeToRemove, "Automação de tarefas."),
        new("MicrosoftCorporationII.MicrosoftFamily", "Família Microsoft", AppAdvice.SafeToRemove, "Controle parental."),
        new("Microsoft.Windows.DevHome", "Dev Home", AppAdvice.SafeToRemove, "Painel para desenvolvedores (descontinuado)."),
        new("MicrosoftTeams", "Microsoft Teams (pessoal)", AppAdvice.SafeToRemove, "Teams para uso pessoal."),
        new("MSTeams", "Microsoft Teams", AppAdvice.SafeToRemove, "Teams pré-instalado."),
        new("king.com.*", "Jogos promocionais King (Candy Crush etc.)", AppAdvice.SafeToRemove, "Jogos instalados como propaganda."),
        new("Disney.*", "Disney+ (promocional)", AppAdvice.SafeToRemove, "App instalado como propaganda."),

        // Remova se não usar
        new("microsoft.windowscommunicationsapps", "Email e Calendário", AppAdvice.RemoveIfUnused, "Apps antigos de e-mail e calendário."),
        new("Microsoft.OutlookForWindows", "Outlook (novo)", AppAdvice.RemoveIfUnused, "Novo Outlook."),
        new("Microsoft.YourPhone", "Vincular ao Celular", AppAdvice.RemoveIfUnused, "Integração com o celular."),
        new("Microsoft.ZuneMusic", "Groove / Media Player", AppAdvice.RemoveIfUnused, "Player de música da loja."),
        new("Microsoft.WindowsAlarms", "Relógio e Alarmes", AppAdvice.RemoveIfUnused, "Alarmes, timer e relógio mundial."),
        new("Microsoft.WindowsCamera", "Câmera", AppAdvice.RemoveIfUnused, "App de câmera. Webcam em outros apps continua funcionando."),
        new("Microsoft.WindowsSoundRecorder", "Gravador de Voz", AppAdvice.RemoveIfUnused, "Gravador de áudio."),
        new("Microsoft.MicrosoftStickyNotes", "Notas Autoadesivas", AppAdvice.RemoveIfUnused, "Notas na área de trabalho; as notas ficam na sua conta Microsoft."),
        new("Microsoft.WindowsCalculator", "Calculadora", AppAdvice.RemoveIfUnused, "Calculadora do Windows."),
        new("Microsoft.Windows.Photos", "Fotos", AppAdvice.RemoveIfUnused, "Visualizador de imagens padrão. Sem ele, escolha outro visualizador."),
        new("Microsoft.ScreenSketch", "Ferramenta de Captura", AppAdvice.RemoveIfUnused, "Usada pelo Win+Shift+S e pela tecla Print Screen."),
        new("Microsoft.Paint", "Paint", AppAdvice.RemoveIfUnused, "Paint do Windows 11."),
        new("Microsoft.WindowsNotepad", "Bloco de Notas", AppAdvice.RemoveIfUnused, "Bloco de Notas do Windows 11."),
        new("Microsoft.Office.OneNote", "OneNote para Windows 10", AppAdvice.RemoveIfUnused, "Versão antiga do OneNote."),
        new("Microsoft.Todos", "Microsoft To Do", AppAdvice.RemoveIfUnused, "Lista de tarefas."),
        new("MicrosoftCorporationII.QuickAssist", "Assistência Rápida", AppAdvice.RemoveIfUnused, "Suporte remoto entre PCs."),
        new("Microsoft.Copilot", "Copilot", AppAdvice.RemoveIfUnused, "Assistente Copilot."),
        new("SpotifyAB.SpotifyMusic", "Spotify", AppAdvice.RemoveIfUnused, "Spotify (versão da loja)."),

        // Mantenha se joga
        new("Microsoft.GamingApp", "Xbox", AppAdvice.KeepForGaming, "Necessário para instalar e abrir jogos do Game Pass / Xbox no PC."),
        new("Microsoft.XboxIdentityProvider", "Xbox Identity Provider", AppAdvice.KeepForGaming, "Login da conta Xbox dentro de jogos (Minecraft, Forza, Halo, Game Pass)."),
        new("Microsoft.Xbox.TCUI", "Xbox TCUI", AppAdvice.KeepForGaming, "Telas de amigos/convites da Xbox Live usadas por jogos."),
        new("Microsoft.XboxGamingOverlay", "Xbox Game Bar", AppAdvice.KeepForGaming, "Overlay Win+G. O driver AMD 3D V-Cache (Ryzen X3D de dois CCDs) usa o Game Bar para detectar jogos."),
        new("Microsoft.XboxGameOverlay", "Xbox Game Overlay", AppAdvice.KeepForGaming, "Componente do Game Bar."),
    ];

    /// <summary>Never offered for removal: Windows, the Store/WinGet, codecs, runtimes and hardware control panels depend on these.</summary>
    private static readonly string[] Protected =
    [
        "Microsoft.WindowsStore", "Microsoft.StorePurchaseApp", "Microsoft.DesktopAppInstaller", "Microsoft.Winget.Source",
        "Microsoft.SecHealthUI", "Microsoft.GamingServices", "Microsoft.MicrosoftEdge", "Microsoft.WebMediaExtensions",
        "Microsoft.Services.Store.Engagement", "Microsoft.WindowsTerminal",
    ];
    private static readonly string[] ProtectedPrefixes =
    [
        "Microsoft.VCLibs", "Microsoft.UI.Xaml", "Microsoft.NET.", "Microsoft.WindowsAppRuntime", "Microsoft.LanguageExperiencePack",
        "Microsoft.MicrosoftEdge", "Microsoft.Edge", "Microsoft.WebView", "MicrosoftWindows.", "Microsoft.Windows.ShellExperienceHost",
        "Microsoft.Windows.StartMenuExperienceHost", "NVIDIACorp.", "AdvancedMicroDevicesInc", "AppUp.Intel", "RealtekSemiconductorCorp.",
        "DolbyLaboratories.", "DTSInc.", "WavesAudio.",
    ];
    private static readonly Regex CodecExtension = new(@"^Microsoft\.\w+(Image|Video|Audio)Extension(s)?$", RegexOptions.IgnoreCase);

    public static bool IsProtected(string name) =>
        Protected.Contains(name, StringComparer.OrdinalIgnoreCase) ||
        ProtectedPrefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase)) ||
        CodecExtension.IsMatch(name);

    public static BuiltInApp? Find(string packageName) => Apps.FirstOrDefault(a => a.Matches(packageName));

    /// <summary>
    /// What the screen offers: catalog apps, plus other Store-installed apps (unclassified). Sideloaded/developer
    /// packages (e.g. desktop apps packaged as AppX) and anything protected are never listed.
    /// </summary>
    public static bool IsOffered(AppxPackage p) =>
        !IsProtected(p.Name) && (Find(p.Name) is not null || p.SignatureKind.Equals("Store", StringComparison.OrdinalIgnoreCase));
}

/// <summary>Store/AppX apps for the current user via Windows PowerShell's Appx module (fixed commands, validated arguments).</summary>
public sealed partial class AppxService
{
    public static readonly string PowerShell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(3);
    private readonly ProcessRunner _runner;

    public AppxService(ProcessRunner runner)
    {
        _runner = runner;
        runner.Allow(PowerShell);
    }

    [GeneratedRegex(@"^[A-Za-z0-9.\-]+_[0-9.]+_[A-Za-z0-9]+_[A-Za-z0-9.\-~]*_[a-z0-9]+$")] private static partial Regex FullNamePattern();
    [GeneratedRegex(@"^[A-Za-z0-9.\-]+_[a-z0-9]+$")] public static partial Regex FamilyNamePattern();

    public List<AppxPackage> List()
    {
        const string script = "$ProgressPreference='SilentlyContinue';[Console]::OutputEncoding=[Text.Encoding]::UTF8;" +
            "@(Get-AppxPackage | Where-Object { -not $_.IsFramework -and -not $_.NonRemovable -and \"$($_.SignatureKind)\" -ne 'System' } | " +
            "Select-Object Name,PackageFullName,PackageFamilyName,@{n='Version';e={\"$($_.Version)\"}},InstallLocation,@{n='SignatureKind';e={\"$($_.SignatureKind)\"}}) | ConvertTo-Json -Compress";
        var r = Run(script);
        return ParseList(r);
    }

    public static List<AppxPackage> ParseList(string json)
    {
        json = json.Trim();
        if (json.Length == 0) return [];
        using var doc = JsonDocument.Parse(json);
        var items = doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement.EnumerateArray().ToList() : [doc.RootElement];
        string S(JsonElement e, string p) => e.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
        return [.. items.Select(e => new AppxPackage(S(e, "Name"), S(e, "PackageFullName"), S(e, "PackageFamilyName"), S(e, "Version"),
            S(e, "InstallLocation"), S(e, "SignatureKind")))];
    }

    public void Remove(string fullName)
    {
        if (!FullNamePattern().IsMatch(fullName)) throw new ArgumentException($"Nome de pacote inválido: {fullName}");
        Run($"$ProgressPreference='SilentlyContinue';Remove-AppxPackage -Package '{fullName}' -ErrorAction Stop");
    }

    /// <summary>Re-registers a package whose files are still on disk (kept by Windows for other users / provisioning).</summary>
    public void Register(string installLocation)
    {
        var manifest = Path.Combine(installLocation, "AppxManifest.xml");
        string[] allowedRoots =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps") + Path.DirectorySeparatorChar,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "SystemApps") + Path.DirectorySeparatorChar,
        ];
        var full = Path.GetFullPath(installLocation);
        if (full.Contains('\'') || !allowedRoots.Any(r => full.StartsWith(r, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException($"Local de pacote inválido: {installLocation}"); // trust boundary: may come from an imported backup
        if (!File.Exists(manifest))
            throw new FileNotFoundException("Os arquivos do app não estão mais no disco. Reinstale-o pela Microsoft Store.");
        Run($"$ProgressPreference='SilentlyContinue';Add-AppxPackage -Register '{manifest}' -DisableDevelopmentMode -ErrorAction Stop");
    }

    private string Run(string script)
    {
        var r = _runner.RunAsync(PowerShell, ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", script], Timeout)
            .GetAwaiter().GetResult();
        if (r.ExitCode != 0 || r.TimedOut) throw new InvalidOperationException($"PowerShell falhou: {(r.StdErr + r.StdOut).Trim()}");
        return r.StdOut;
    }
}

/// <summary>
/// appx:{PackageFamilyName} — whether a Store app is installed for this user. Value: "FullName|InstallLocation", or null when absent.
/// Writing null removes it; writing the original value re-registers it from disk.
/// </summary>
public sealed class AppxSetting(string familyName, AppxService service) : ISetting
{
    public string Target => $"appx:{familyName}";

    public string? Read() =>
        service.List().FirstOrDefault(p => p.FamilyName.Equals(familyName, StringComparison.OrdinalIgnoreCase)) is { } p
            ? $"{p.FullName}|{p.InstallLocation}" : null;

    public void Write(string? value)
    {
        if (value is null)
        {
            if (Read() is { } current) service.Remove(current.Split('|')[0]);
            return;
        }
        var parts = value.Split('|');
        if (parts.Length != 2) throw new ArgumentException($"Valor inválido para {Target}");
        service.Register(parts[1]);
    }

    public static Tweak RemoveTweak(AppxPackage p, AppxService service)
    {
        var known = BuiltInAppCatalog.Find(p.Name);
        return new()
        {
            Id = $"appx:{p.FamilyName}",
            Meta = new($"Remover app: {known?.FriendlyName ?? p.Name}", known?.Description ?? p.Name,
                "Tirar do Windows um app que você não usa.", "Menos itens no menu Iniciar e menos atualizações/tarefas em segundo plano. Não aumenta FPS.",
                known?.Advice == AppAdvice.KeepForGaming ? "Pode impedir jogos Xbox/Game Pass de funcionar." : "O app deixa de existir para a sua conta.",
                "Windows 10 e 11 (somente para o usuário atual).", false,
                "Microsoft Learn — Remove-AppxPackage / Add-AppxPackage.", Evidence.Comprovado, TweakCategory.Aplicativos),
            Values = () => [(new AppxSetting(p.FamilyName, service), null)],
        };
    }
}
