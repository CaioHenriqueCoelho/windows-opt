using GSM.Core.Execution;
using GSM.Core.Hardware;
using GSM.Core.Security;
using Microsoft.Win32;

namespace GSM.Core.Tweaks;

/// <summary>
/// Every optimization the app knows. Classification and sources follow docs/PLANEJAMENTO.md §5.2.
/// Nothing here touches Defender, Firewall, Windows Update, UAC or services.
/// </summary>
public static class TweakCatalog
{
    private static readonly Guid SubUsb = new("2a737441-1930-4402-8d77-b2bebba308a3");
    private static readonly Guid UsbSelectiveSuspend = new("48e6b7a6-50f5-4782-a5d4-53bb8f07e226");
    private static readonly Guid SubPciExpress = new("501a4d13-42af-4429-9fd1-a8218c268e20");
    private static readonly Guid PcieAspm = new("ee12f906-d277-404b-b6da-e5fa1a576df5");
    private static readonly Guid SubProcessor = new("54533251-82be-4824-96c1-47b60b740d00");
    private static readonly Guid ProcMinState = new("893dee8e-2bef-41e0-89c6-b55d0929964c");
    public static readonly Guid HighPerformancePlan = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");

    private static RegistrySetting Hkcu(string path, string name, RegKind kind = RegKind.DWord) => new(RegistryHive.CurrentUser, path, name, kind);
    private static RegistrySetting Hklm(string path, string name, RegKind kind = RegKind.DWord) => new(RegistryHive.LocalMachine, path, name, kind);

    private static bool HasDedicatedGpu(SystemSnapshot s) => s.Gpus.Any(g =>
        g.Vendor.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) || g.Vendor.Contains("AMD", StringComparison.OrdinalIgnoreCase) ||
        g.Vendor.Contains("Advanced Micro Devices", StringComparison.OrdinalIgnoreCase));

    /// <summary>Dual-CCD Ryzen X3D (7900X3D/7950X3D/9900X3D/9950X3D): the V-Cache driver relies on the Balanced plan and core parking.</summary>
    public static bool IsDualCcdX3D(SystemSnapshot s) => s.Cpu is { } c && c.Name.Contains("X3D") && c.Cores > 8;

    private static Func<SystemSnapshot, Compatibility> MinBuild(int build, string name) =>
        s => s.Windows is { } w && w.Build < build ? Compatibility.No($"Requer {name} (build {build}+). Este PC: build {w.Build}.") : Compatibility.Ok;

    public static List<Tweak> Build(ProcessRunner runner) =>
    [
        // ───────────── Gaming ─────────────
        new()
        {
            Id = "gaming.game-mode",
            Meta = new("Modo de Jogo",
                "Mantém o Modo de Jogo do Windows ligado.",
                "Priorizar o jogo em execução e suspender atividades como instalação de drivers pelo Windows Update e notificações de reinício.",
                "Menos interrupções durante o jogo; ganho de FPS pequeno e maior em PCs com muita atividade em segundo plano.",
                "Nenhum relevante. Já vem ligado por padrão.",
                "Windows 10 1703+ e Windows 11.", false,
                "Microsoft Support — \"Usar o Modo de Jogo no Windows\".",
                Evidence.Comprovado, TweakCategory.Gaming),
            AppliedLabel = "Ligado", NotAppliedLabel = "Desligado",
            Values = () => [(new DefaultWhenAbsent(Hkcu(@"Software\Microsoft\GameBar", "AutoGameModeEnabled"), "1"), "1")], // on by default since 1903
        },
        new()
        {
            Id = "gaming.background-recording-off",
            Meta = new("Gravação em segundo plano (Game DVR) desligada",
                "Desliga a captura contínua do Xbox Game Bar (\"Gravar o que aconteceu\").",
                "Impedir que o codificador de vídeo fique gravando o tempo todo enquanto você joga.",
                "Libera GPU/encoder e um pouco de CPU; reduz quedas de FPS ligadas à captura.",
                "Não será possível salvar clipes retroativos pelo Game Bar (Win+Alt+G). Capturas manuais continuam funcionando.",
                "Windows 10 e 11.", false,
                "Microsoft Support — \"Opções para otimizar o desempenho em jogos no Windows 11\" e configurações de Captura do Xbox Game Bar.",
                Evidence.Comprovado, TweakCategory.Gaming),
            AppliedLabel = "Desligada", NotAppliedLabel = "Ligada / padrão",
            Values = () =>
            [
                (Hkcu(@"System\GameConfigStore", "GameDVR_Enabled"), "0"),
                (Hkcu(@"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled"), "0"),
            ],
        },
        new()
        {
            Id = "gaming.hags",
            Meta = new("Agendamento de GPU acelerado por hardware (HAGS)",
                "Deixa a própria GPU gerenciar sua fila de memória de vídeo em vez do Windows.",
                "Reduzir a sobrecarga da CPU no envio de quadros e habilitar recursos que dependem dele.",
                "Ganho pequeno e variável de latência/FPS. Obrigatório para o DLSS Frame Generation (NVIDIA RTX 40/50).",
                "Em alguns jogos/drivers antigos pode causar stutter; se ocorrer, restaure.",
                "Windows 10 2004+ e GPU/driver compatíveis (NVIDIA GTX 10+, AMD RX 5000+). O Windows ignora o ajuste se o driver não suportar.", true,
                "DirectX Developer Blog — \"Hardware Accelerated GPU Scheduling\" (2020).",
                Evidence.DependenteDeHardware, TweakCategory.Gaming),
            RequiresAdmin = true,
            Values = () => [(Hklm(@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode"), "2")],
            Check = s => !HasDedicatedGpu(s) ? Compatibility.No("Nenhuma GPU NVIDIA/AMD detectada.") : MinBuild(19041, "Windows 10 2004")(s),
        },
        new()
        {
            Id = "gaming.vrr",
            Meta = new("Taxa de atualização variável (VRR) do Windows",
                "Estende o VRR (G-SYNC/FreeSync) a jogos DirectX 11/12 que não o suportam nativamente.",
                "Eliminar tearing sem a latência do V-Sync nesses jogos.",
                "Imagem mais fluida quando o FPS fica abaixo da frequência do monitor.",
                "Nenhum relevante; só tem efeito com monitor e driver compatíveis com VRR.",
                "Windows 10 1903+, monitor G-SYNC/FreeSync e VRR ativado no driver da GPU.", false,
                "Microsoft Support — \"Configurações de elementos gráficos: taxa de atualização variável\".",
                Evidence.DependenteDeHardware, TweakCategory.Gaming),
            AppliedLabel = "Ligado", NotAppliedLabel = "Desligado / padrão",
            Values = () => [(new DirectXGlobalSetting("VRROptimizeEnable"), "1")],
            Check = s => !HasDedicatedGpu(s) ? Compatibility.No("Nenhuma GPU NVIDIA/AMD detectada.") : MinBuild(18362, "Windows 10 1903")(s),
        },
        new()
        {
            Id = "gaming.mouse-acceleration-off",
            Meta = new("Aceleração do mouse desligada",
                "Desmarca \"Aumentar precisão do ponteiro\" (a aceleração do mouse do Windows).",
                "Fazer o cursor andar sempre a mesma distância para o mesmo movimento da mão.",
                "Mira mais consistente e memória muscular em jogos que usam o cursor do Windows. Jogos com \"raw input\" já ignoram essa opção.",
                "O ponteiro fica mais lento em movimentos rápidos no Windows; ajuste a velocidade/DPI se preferir. Questão de gosto fora dos jogos.",
                "Windows 10 e 11. Aplica na hora, sem reiniciar.", false,
                "Microsoft Learn — \"Taking Advantage of High-Definition Mouse Movement\" (raw input); explicações de How-To Geek e Tom's Hardware.",
                Evidence.DependenteDeJogo, TweakCategory.Gaming),
            AppliedLabel = "Desligada", NotAppliedLabel = "Ligada",
            Values = () => [(new MouseAccelerationSetting(), MouseAccelerationSetting.Off)],
        },
        new()
        {
            Id = "gaming.windowed-optimizations",
            Meta = new("Otimizações para jogos em janela",
                "Usa o modelo de apresentação \"flip\" em jogos DirectX 10/11 em janela ou tela cheia sem bordas.",
                "Dar a jogos em janela a mesma latência da tela cheia exclusiva.",
                "Menor latência de entrada e habilita Auto HDR e VRR nesses jogos.",
                "Raros problemas de compatibilidade com jogos muito antigos; pode ser desativado por jogo.",
                "Somente Windows 11 22H2 ou mais recente.", false,
                "DirectX Developer Blog — \"Optimizations for windowed games in Windows 11\" (2022).",
                Evidence.Comprovado, TweakCategory.Gaming),
            AppliedLabel = "Ligado", NotAppliedLabel = "Desligado / padrão",
            Values = () => [(new DirectXGlobalSetting("SwapEffectUpgradeEnable"), "1")],
            Check = MinBuild(22621, "Windows 11 22H2"),
        },

        // ───────────── Desempenho ─────────────
        new()
        {
            Id = "power.high-performance-plan",
            Meta = new("Plano de energia Alto desempenho",
                "Ativa o plano \"Alto desempenho\" do Windows.",
                "Manter a CPU e os barramentos sem economia agressiva de energia.",
                "Em CPUs modernas a diferença de FPS para o plano Equilibrado costuma ser pequena; pode reduzir microtravadas em alguns sistemas.",
                "Maior consumo e temperatura em repouso.",
                "Desktops. NÃO recomendado para Ryzen X3D com dois CCDs (7900X3D/7950X3D/9900X3D/9950X3D), que dependem do plano Equilibrado.", false,
                "Microsoft Learn — \"Power and performance tuning\"; AMD — driver \"3D V-Cache Performance Optimizer\".",
                Evidence.DependenteDeHardware, TweakCategory.Desempenho),
            AppliedLabel = "Alto desempenho", NotAppliedLabel = "Outro plano",
            Values = () => [(new ActivePowerPlanSetting(), HighPerformancePlan.ToString())],
            Check = s => IsDualCcdX3D(s) ? Compatibility.No("Ryzen X3D com dois CCDs: mantenha o plano Equilibrado.")
                : !PowerApi.SchemeExists(HighPerformancePlan) ? Compatibility.No("O plano Alto desempenho não existe neste sistema.")
                : Compatibility.Ok,
        },
        new()
        {
            Id = "power.processor-min-100",
            Meta = new("Estado mínimo do processador 100%",
                "No plano ativo, impede que a CPU reduza o clock base quando ociosa (na tomada).",
                "Evitar a demora para subir o clock em cargas que alternam rápido.",
                "Pode reduzir microtravadas em alguns jogos; o boost moderno já reage em milissegundos, então o ganho costuma ser pequeno.",
                "Mais consumo e temperatura em repouso.",
                "Desktops. Afeta apenas o plano de energia ativo.", false,
                "Microsoft Learn — \"Processor power management options\".",
                Evidence.DependenteDeHardware, TweakCategory.Desempenho),
            AppliedLabel = "100%", NotAppliedLabel = "Padrão do plano",
            Values = () => [(PowerSetting.InActivePlan(SubProcessor, ProcMinState), "100")],
        },
        new()
        {
            Id = "desempenho.visual-effects-best-performance",
            Meta = new("Efeitos visuais: melhor desempenho (visual mais simples)",
                "Escreve em UserPreferencesMask o mesmo valor que \"Ajustar para obter um melhor desempenho\" em Opções de Desempenho grava: desliga sombras, animações, miniaturas e o Peek de uma vez. O Windows fica com aparência de \"clássico\".",
                "Reduzir o trabalho do Explorer/DWM ao desenhar janelas, menus e a barra de tarefas.",
                "Desktop mais simples e um pouco mais leve em PCs fracos. NÃO aumenta o FPS dentro do jogo: a tela cheia exclusiva e o modo flip do Windows 10/11 já ignoram esses efeitos.",
                "Visual bem mais simples: sem sombras, sem animações, sem miniaturas na barra de tarefas, sem Peek.",
                "Windows 10 e 11. Alguns efeitos só mudam depois de sair da conta e entrar de novo (ou reiniciar o Explorer); confirmei que pelo menos um (mostrar conteúdo ao arrastar) já muda na hora, sem reiniciar nada.", true,
                "Microsoft Learn — UserPreferencesMask (REG_BINARY, formato documentado); valor \"melhor desempenho\" usado pelo WinUtil (Chris Titus Tech); testado neste projeto.",
                Evidence.SemBeneficioConsistente, TweakCategory.Desempenho),
            AppliedLabel = "Melhor desempenho", NotAppliedLabel = "Padrão (melhor aparência)",
            Values = () => [(Hkcu(@"Control Panel\Desktop", "UserPreferencesMask", RegKind.Binary), "9012038010000000")],
        },

        // ───────────── Sistema ─────────────
        new()
        {
            Id = "system.background-apps-off",
            Meta = new("Aplicativos em segundo plano desligados",
                "Desliga a permissão dos apps da Microsoft Store continuarem rodando em segundo plano (GlobalUserDisabled).",
                "Impedir que apps da Store atualizem conteúdo ou mandem notificações quando você não está usando eles.",
                "Menos CPU/RAM ocupada por apps da Store parados. NÃO afeta Steam, Epic, launchers ou jogos Win32 — só apps da Microsoft Store.",
                "Apps da Store (e-mail, clima, etc.) param de atualizar conteúdo e notificações enquanto fechados.",
                "Windows 10 e 11. Pode exigir reiniciar para parar apps que já estavam rodando.", true,
                "Comunidade (Winaero, TenForums): mesmo interruptor de Configurações > Privacidade > Aplicativos em segundo plano.",
                Evidence.SemBeneficioConsistente, TweakCategory.Sistema),
            AppliedLabel = "Desligados", NotAppliedLabel = "Ligados (padrão)",
            Values = () => [(new DefaultWhenAbsent(Hkcu(@"Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled"), "0"), "1")],
        },
        new()
        {
            Id = "system.usb-selective-suspend-off",
            Meta = new("Suspensão seletiva de USB desligada",
                "No plano ativo, impede o Windows de suspender portas USB ociosas (na tomada).",
                "Evitar atrasos ou desconexões de mouse, teclado e headset ao \"acordar\" a porta.",
                "Corrige travadas/desconexões de periféricos em alguns sistemas. Não aumenta FPS.",
                "Consumo um pouco maior; irrelevante em desktop.",
                "Desktops. Afeta apenas o plano de energia ativo.", false,
                "Microsoft Learn — \"USB selective suspend\".",
                Evidence.DependenteDeHardware, TweakCategory.Sistema),
            AppliedLabel = "Desligada", NotAppliedLabel = "Ligada",
            Values = () => [(PowerSetting.InActivePlan(SubUsb, UsbSelectiveSuspend), "0")],
        },
        new()
        {
            Id = "system.pcie-aspm-off",
            Meta = new("Gerenciamento de energia do PCI Express desligado",
                "No plano ativo, desliga o ASPM (economia de energia do link PCIe) na tomada.",
                "Evitar a latência de saída do modo de economia em GPU e SSD NVMe.",
                "Ganho de FPS não comprovado; pode ajudar em casos raros de stutter ligado ao link PCIe.",
                "Consumo um pouco maior em repouso.",
                "Desktops. Afeta apenas o plano de energia ativo. O plano Alto desempenho já vem com ASPM desligado.", false,
                "Microsoft Learn — \"PCI Express settings: Link State Power Management\".",
                Evidence.DependenteDeHardware, TweakCategory.Sistema),
            AppliedLabel = "Desligado", NotAppliedLabel = "Ligado",
            Values = () => [(PowerSetting.InActivePlan(SubPciExpress, PcieAspm), "0")],
        },
        new()
        {
            Id = "system.trim-enabled",
            Meta = new("TRIM ativado para SSDs",
                "Garante que o Windows envia o comando TRIM aos SSDs.",
                "Manter o desempenho de escrita e a vida útil do SSD ao longo do tempo.",
                "Evita a queda de desempenho do SSD com o uso.",
                "Nenhum. É o padrão do Windows; só muda algo se tiver sido desativado.",
                "Qualquer Windows com SSD.", false,
                "Microsoft Learn — \"fsutil behavior\" (DisableDeleteNotify).",
                Evidence.Comprovado, TweakCategory.Sistema),
            RequiresAdmin = true,
            Values = () => [(new DefaultWhenAbsent(Hklm(@"SYSTEM\CurrentControlSet\Control\FileSystem", "DisableDeleteNotification"), "0"), "0")],
            Check = s => s.Disks.Any(d => d.MediaType == "SSD") ? Compatibility.Ok : Compatibility.No("Nenhum SSD detectado."),
        },
        new()
        {
            Id = "system.pagefile-auto",
            Meta = new("Arquivo de paginação gerenciado pelo sistema",
                "Volta o arquivo de paginação para o tamanho automático do Windows.",
                "Evitar falhas por falta de memória virtual em jogos que reservam muita memória.",
                "Elimina travamentos e fechamentos causados por pagefile desativado ou pequeno demais.",
                "Usa algum espaço em disco (o Windows ajusta conforme a necessidade).",
                "Qualquer Windows.", true,
                "Microsoft Learn — \"How to determine the appropriate page file size for 64-bit versions of Windows\".",
                Evidence.Comprovado, TweakCategory.Sistema),
            RequiresAdmin = true,
            AppliedLabel = "Automático", NotAppliedLabel = "Manual / desativado",
            Values = () => [(Hklm(@"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "PagingFiles", RegKind.MultiString), @"?:\pagefile.sys")],
        },

        // ───────────── Avançado (aplicáveis, com confirmação) ─────────────
        new()
        {
            Id = "advanced.hvci-off",
            Meta = new("Integridade de Memória (HVCI) desligada",
                "Desliga a Integridade de Memória (isolamento de núcleo / VBS).",
                "Remover a sobrecarga da virtualização na verificação de código do kernel.",
                "Microsoft reconhece impacto em jogos. Testes publicados: 0–10%, maior em CPUs sem MBEC/GMET (Intel anterior à 7ª geração, AMD anterior a Zen 2).",
                "REDUZ A SEGURANÇA: drivers maliciosos ficam mais fáceis de explorar. Alguns anti-cheats verificam recursos de segurança do Windows.",
                "Windows 10/11 com Integridade de Memória ligada e não bloqueada por política/UEFI.", true,
                "Microsoft Support — \"Opções para otimizar o desempenho em jogos no Windows 11\".",
                Evidence.DependenteDeHardware, TweakCategory.Avancado),
            RequiresAdmin = true,
            AppliedLabel = "Desligada", NotAppliedLabel = "Ligada",
            DangerWarning = "Isto desliga uma proteção de segurança do Windows (Integridade de Memória). Seu PC fica mais exposto a drivers maliciosos. Faça isso só se mediu ganho real no seu hardware.",
            Values = () => [(new DefaultWhenAbsent(Hklm(@"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled"), "0"), "0")],
            Check = _ => HvciLocked() ? Compatibility.No("A Integridade de Memória está bloqueada por política ou UEFI; altere pela política que a ativou.") : Compatibility.Ok,
        },
        new()
        {
            Id = "advanced.remove-useplatformclock",
            Meta = new("Remover \"useplatformclock\" (HPET forçado) da inicialização",
                "Remove o elemento useplatformclock do BCD, se algum tweak antigo o definiu.",
                "Voltar ao temporizador escolhido pelo Windows. Forçar o HPET torna as leituras de tempo mais caras.",
                "Corrige perda de desempenho causada por HPET forçado. Se o elemento não existe, não há nada a fazer.",
                "Nenhum conhecido. Antes de alterar, o BCD inteiro é exportado para a pasta de dados do app.",
                "Somente com o elemento definido; exige administrador para verificar.", true,
                "Microsoft Learn — \"BCDEdit /set\" (useplatformclock).",
                Evidence.Comprovado, TweakCategory.Avancado),
            RequiresAdmin = true,
            AppliedLabel = "Não definido (padrão)", NotAppliedLabel = "Definido",
            DangerWarning = "Isto altera a configuração de inicialização (BCD). Um backup completo do BCD será exportado antes.",
            Values = () => [(new BcdSetting("useplatformclock", runner), null)],
            Check = _ => Elevation.IsElevated ? Compatibility.Ok : Compatibility.No("Abra o app como administrador para verificar a configuração de inicialização."),
        },
        new()
        {
            Id = "advanced.remove-disabledynamictick",
            Meta = new("Remover \"disabledynamictick\" da inicialização",
                "Remove o elemento disabledynamictick do BCD, se algum tweak antigo o definiu.",
                "Voltar ao comportamento padrão do timer do Windows.",
                "Sem evidência consistente de que desativar o dynamic tick ajude; removê-lo devolve a economia de energia padrão.",
                "Nenhum conhecido. Antes de alterar, o BCD inteiro é exportado para a pasta de dados do app.",
                "Somente com o elemento definido; exige administrador para verificar.", true,
                "Microsoft Learn — \"BCDEdit /set\" (disabledynamictick).",
                Evidence.SemBeneficioConsistente, TweakCategory.Avancado),
            RequiresAdmin = true,
            AppliedLabel = "Não definido (padrão)", NotAppliedLabel = "Definido",
            DangerWarning = "Isto altera a configuração de inicialização (BCD). Um backup completo do BCD será exportado antes.",
            Values = () => [(new BcdSetting("disabledynamictick", runner), null)],
            Check = _ => Elevation.IsElevated ? Compatibility.Ok : Compatibility.No("Abra o app como administrador para verificar a configuração de inicialização."),
        },

        // ───────────── Segurança (nunca desliga proteção; só desempenho e agendamento) ─────────────
        new()
        {
            Id = "security.defender-scan-cpu-limit",
            Meta = new("Limite de CPU nas varreduras do Windows Defender",
                "Reduz o percentual máximo de CPU que o Defender usa durante as varreduras agendadas (Set-MpPreference -ScanAvgCPULoadFactor), do padrão de 50% para 20%.",
                "Deixar mais CPU livre para o jogo se uma varredura cair no meio de uma sessão.",
                "Varreduras demoram mais para terminar. A proteção em tempo real não usa esse limite e não é afetada.",
                "Nenhum efeito na proteção: é só um limite de desempenho, reversível a qualquer momento.",
                "Windows 10 e 11 com Windows Defender ativo. Requer administrador. Funciona mesmo com a Proteção contra Adulteração ligada — testado neste projeto.", false,
                "Microsoft Learn — Set-MpPreference (ScanAvgCPULoadFactor).",
                Evidence.Comprovado, TweakCategory.Seguranca),
            RequiresAdmin = true,
            AppliedLabel = "20%", NotAppliedLabel = "Padrão (50%)",
            Values = () => [(new DefenderScanCpuLimitSetting(runner), "20")],
        },

        // ───────────── Avançado (somente classificação — não aplicáveis de propósito) ─────────────
        Info("info.core-parking", "Desativar CPU/Core Parking",
            "O Windows já desestaciona núcleos sob carga. Em Ryzen X3D com dois CCDs, desativar quebra a escolha do CCD com V-Cache e pode PIORAR o desempenho.",
            "AMD — driver \"3D V-Cache Performance Optimizer\"; Microsoft Learn — \"Processor power management options\".", Evidence.Desaconselhado),
        Info("info.timer-resolution", "Forçar Timer Resolution global",
            "Desde o Windows 10 2004, timeBeginPeriod vale por processo; jogos que precisam de 1 ms já pedem. Forçar globalmente não tem ganho consistente e aumenta o consumo.",
            "Microsoft Learn — timeBeginPeriod (Remarks).", Evidence.SemBeneficioConsistente),
        Info("info.hpet-device", "Desativar HPET no Gerenciador de Dispositivos/BIOS",
            "Sem ganho consistente em testes; o Windows escolhe o timer adequado. (Remover o HPET FORÇADO via useplatformclock está disponível acima.)",
            "Microsoft Learn — BCDEdit /set.", Evidence.SemBeneficioConsistente),
        Info("info.mmcss", "Ajustes do MMCSS (SystemResponsiveness, NetworkThrottlingIndex, tarefa \"Games\")",
            "Afetam apenas aplicativos registrados no MMCSS, o que a maioria dos jogos não faz. Testes não mostram ganho.",
            "Microsoft Learn — \"Multimedia Class Scheduler Service\".", Evidence.SemBeneficioConsistente),
        Info("info.priority-separation", "Win32PrioritySeparation",
            "O padrão já favorece a janela em primeiro plano. Sem ganho consistente.",
            "Microsoft Learn — documentação do agendador de threads.", Evidence.SemBeneficioConsistente),
        Info("info.process-priority", "Prioridade fixa de processo para jogos",
            "Pode ajudar em jogos limitados pela CPU com muito ruído em segundo plano, mas alguns anti-cheats bloqueiam ou estranham. Avaliar por jogo, com medição.",
            "Microsoft Learn — Scheduling Priorities.", Evidence.DependenteDeJogo),
        Info("info.fso", "Desativar otimizações de tela cheia",
            "Resolve stutter em alguns jogos antigos; na maioria não muda nada. Avaliar por jogo.",
            "Relatos de comunidade; sem documentação oficial de ganho geral.", Evidence.DependenteDeJogo),
        Info("info.services", "Desativar serviços do Windows em massa",
            "Ganho não mensurável e quebra recursos (impressão, Bluetooth, Store, Xbox, anti-cheat). Este app nunca faz isso.",
            "Análise do WinUtil e debloaters; ausência de ganho medido.", Evidence.Desaconselhado),
        Info("info.nagle", "Desativar algoritmo de Nagle (TcpAckFrequency/TCPNoDelay)",
            "A maioria dos jogos online usa UDP ou já define TCP_NODELAY. Sem efeito mensurável.",
            "Microsoft Learn — documentação TCP/IP.", Evidence.SemBeneficioConsistente),
        Info("info.tcp-autotuning", "Desativar TCP Auto-Tuning",
            "Reduz a velocidade de downloads e não altera a latência de jogos.",
            "Microsoft Learn — \"netsh interface tcp\".", Evidence.Desaconselhado),
        Info("info.ultimate-plan", "Plano Desempenho Máximo (Ultimate Performance)",
            "Criado para workstations. Sem ganho de FPS documentado sobre Alto desempenho; desaconselhado em Ryzen X3D com dois CCDs.",
            "Microsoft Learn — Power plans.", Evidence.SemBeneficioConsistente),
    ];

    private static Tweak Info(string id, string name, string why, string source, Evidence e) => new()
    {
        Id = id,
        Meta = new(name, why, "—", "—", "—", "—", false, source, e, TweakCategory.Avancado),
    };

    private static bool HvciLocked()
    {
        using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity");
        return k?.GetValue("Locked") is int l && l != 0;
    }
}
