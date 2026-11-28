# Gaming Setup Manager — Fase 1: Planejamento

Status: **plano aprovado e implementado (fases 1–9, versão 1.0.0, 28/11/2026)**. Guia de uso: [USO.md](USO.md).
Data: 2026-11-28 · Máquina de desenvolvimento: Windows 10 Pro 19045, .NET SDK 9.0.316, **sem WinGet instalado**.

---

## 0. Decisões que precisam do seu OK

| # | Decisão | Proposta | Por quê |
|---|---------|----------|---------|
| 1 | Versão do .NET | **.NET 10 LTS** (suporte até nov/2028) | .NET 8 e .NET 9 saíram de suporte em 10/nov/2026. Exige instalar o SDK do .NET 10 (hoje só há o 9). |
| 2 | Biblioteca de UI | **WPF-UI** (lepoco/wpfui, MIT) | Dá tema escuro Fluent, sidebar (NavigationView), cards e ícones prontos. Evita escrever milhares de linhas de XAML de estilo. |
| 3 | Elevação UAC | App abre como **usuário comum**; ao aplicar algo que exige admin, oferece **reabrir como administrador** | Satisfaz "elevar só quando necessário" sem processo auxiliar e IPC (menos código, menos superfície de ataque). |
| 4 | Histórico/backup | **Arquivo JSON Lines** em `%LOCALAPPDATA%\GamingSetupManager\` (sem SQLite) | Um registro por alteração; exportar/importar = copiar arquivo. SQLite só entra se o volume justificar. |
| 5 | Sensores (temperatura/frequência) | Ler **memória compartilhada do HWiNFO64** (opcional) | A alternativa (LibreHardwareMonitor) usa o driver WinRing0, hoje sinalizado pelo Defender como vulnerável. |

---

## 1. Arquitetura proposta

Três camadas, dois projetos de produção + um de testes:

```
┌──────────────────────── GSM.App (WPF, MVVM) ────────────────────────┐
│ Views (XAML)  ──binding──►  ViewModels (CommunityToolkit.Mvvm)      │
│ Navegação (WPF-UI NavigationView) · DI (Microsoft.Extensions.Hosting)│
└───────────────────────────────┬─────────────────────────────────────┘
                                │ interfaces
┌───────────────────────────── GSM.Core ──────────────────────────────┐
│ Hardware     → WMI/CIM (System.Management), Win32 (EnumDisplaySettings)
│ Installation → WingetService (CLI) + catálogo allowlist (apps.json)
│ Tweaks       → ITweak + tipos declarativos (Registry, PowerCfg, Bcd…)
│ Backup       → ChangeJournal (registra antes/depois, restaura, detecta drift)
│ Execution    → ProcessRunner (allowlist de executáveis, timeout, stdout/stderr)
│ Network / Cleanup / Benchmark / Profiles / Storage (JSON)
│ Logging      → Serilog (arquivo rotativo)
└──────────────────────────────────────────────────────────────────────┘
```

### Contrato central: uma otimização = uma unidade independente

```csharp
public interface ITweak
{
    string Id { get; }                       // estável, usado em perfis e histórico
    TweakMetadata Meta { get; }              // nome, descrição, objetivo, benefício,
                                             // efeitos colaterais, fonte, Evidence, Restart
    bool RequiresAdmin { get; }
    Compatibility CheckCompatibility(SystemSnapshot system);   // nunca aplica se incompatível
    Task<TweakState> GetStateAsync(CancellationToken ct);      // atual vs. recomendado
    Task<ChangeRecord> ApplyAsync(CancellationToken ct);       // grava o valor original ANTES
    Task RevertAsync(ChangeRecord record, CancellationToken ct);
}

public enum Evidence { Comprovado, DependenteDeHardware, DependenteDeJogo, SemBeneficioConsistente, Desaconselhado }
```

A maioria dos ajustes é **declarativa** (dados, não código):

- `RegistryValueTweak(hive, path, name, kind, recommendedValue)`
- `PowerCfgTweak(subgroupGuid, settingGuid, acValue)` — sempre no plano ativo
- Classes próprias só quando necessário (ex.: `BcdDeleteValueTweak`, `StartupEntryTweak`).

Adicionar uma otimização nova = adicionar uma entrada ao catálogo. Nenhuma tela muda: a UI renderiza os cards a partir de `TweakMetadata`.

### Segurança de execução

- `ProcessRunner` só executa binários de uma **allowlist com caminho absoluto** (`%SystemRoot%\System32\powercfg.exe`, `bcdedit.exe`, `sfc.exe`, `dism.exe`, `netsh.exe`, `winget.exe` resolvido). Argumentos via `ArgumentList` (nunca string concatenada com shell).
- Timeout obrigatório por operação; stdout/stderr capturados e gravados no log.
- PowerShell só para cmdlets fixos sem equivalente nativo, com parâmetros validados (ex.: IP de DNS passa por `IPAddress.TryParse`). Nada de scripts arbitrários ou baixados.
- Defender, Firewall, Windows Update, UAC, SmartScreen: **nenhum tweak os toca**. Isso é verificado por teste (lista negra de chaves no catálogo).

### Backup e reversão (Módulo H)

Cada `ChangeRecord`: `Id, TweakId, Categoria, Timestamp, Alvo, ValorOriginal (ou "ausente"), ValorNovo, Sucesso, Erro`.

Restaurar = ler o valor atual → se diferente de `ValorNovo` registrado, **avisar "alterado externamente"** e pedir confirmação → gravar `ValorOriginal` (ou apagar, se era ausente). Restauração individual, por categoria ou total = filtros sobre o mesmo journal. Antes de aplicar um perfil: criar **Ponto de Restauração do Sistema** (WMI `SystemRestore`), avisando se a Proteção do Sistema estiver desligada ou se o Windows recusar por limite de frequência (1 por 24 h por padrão).

---

## 2. Estrutura de pastas

```
superClean/
├─ GamingSetupManager.sln
├─ docs/
│  ├─ PLANEJAMENTO.md            ← este arquivo
│  └─ USO.md                     (Fase 9)
├─ src/
│  ├─ GSM.App/                   WPF
│  │  ├─ Views/                  Dashboard, Hardware, Instalacoes, OtimizacaoWindows,
│  │  │                          OtimizacaoAvancada, Rede, Limpeza, Benchmark,
│  │  │                          MeuSetup, Historico, Configuracoes
│  │  ├─ ViewModels/
│  │  ├─ Controls/               TweakCard, ProgressItem
│  │  ├─ app.manifest            asInvoker + DPI per-monitor
│  │  └─ App.xaml(.cs)           host, DI, tema
│  └─ GSM.Core/
│     ├─ Models/
│     ├─ Hardware/
│     ├─ Installation/   (WingetService, Catalog/apps.json)
│     ├─ Tweaks/         (ITweak, tipos declarativos, Catalog/*.cs)
│     ├─ Backup/
│     ├─ Execution/
│     ├─ Network/
│     ├─ Cleanup/
│     ├─ Benchmark/
│     ├─ Profiles/
│     └─ Storage/
└─ tests/
   └─ GSM.Core.Tests/            xUnit (catálogo, journal, parser PresentMon, perfis)
```

---

## 3. Tecnologias e bibliotecas

| Item | Escolha | Observação |
|------|---------|-----------|
| Runtime | .NET 10 (`net10.0-windows`) | LTS |
| UI | WPF + **WPF-UI** | tema escuro, sidebar, cards, ícones Fluent |
| MVVM | **CommunityToolkit.Mvvm** | source generators (`[ObservableProperty]`, `[RelayCommand]`) |
| DI/Host | Microsoft.Extensions.Hosting | padrão da plataforma |
| Hardware | System.Management (WMI/CIM) | + P/Invoke `EnumDisplaySettings` para monitor |
| Logs | Serilog + Serilog.Sinks.File | rotação diária |
| JSON | System.Text.Json | perfis, catálogo, journal |
| Apps | WinGet CLI (`--source winget`, `--exact`) | API COM do WinGet é complexa em app não empacotado; CLI basta |
| Benchmark | PresentMon (Intel, MIT) | CLI que grava CSV; app calcula métricas |
| Testes | xUnit | |
| Distribuição | `dotnet publish -r win-x64 --self-contained -p:PublishSingleFile=true` | um `.exe` (~70–90 MB); WPF não suporta trimming |

Sem SQLite, sem LibreHardwareMonitor, sem framework de UI extra.

---

## 4. Funcionalidades por prioridade

**P0 — o que você usa logo após formatar (MVP)**
- Dashboard com estado geral + recomendações reais (ex.: monitor a 60 Hz quando suporta 144 Hz; RAM abaixo da velocidade nominal → ativar XMP/EXPO na BIOS; driver de GPU antigo).
- Diagnóstico de hardware completo (Módulo A).
- Central de Instalação via WinGet: catálogo, seleção múltipla/por categoria, detecção de instalado, atualização, progresso por item, log de erro. Detecção de WinGet ausente com link para o App Installer na Microsoft Store.
- Otimizações básicas (Módulo C) com card completo, aplicar/restaurar.
- Backup/Histórico/Restauração (Módulo H).
- Meu Setup: exportar/importar perfil JSON e aplicar o que falta (Módulo J).

**P1**
- Otimizações avançadas (Módulo D) com classificação de evidência e confirmação explícita.
- Perfis Balanced/Gaming/Extreme com tela de revisão (Módulo G).
- Limpeza com pré-visualização + SFC/DISM (Módulo F).
- Rede: ping/jitter/perda, MTU, DNS com backup, diagnóstico TCP, energia da NIC (Módulo E).

**P2**
- Benchmark com PresentMon + comparativo antes/depois; sensores via HWiNFO (Módulo I).
- Teste de velocidade de internet; conexões por processo.
- Duplicar perfis, múltiplos perfis.

**Fora de escopo (e por quê)**
- Desativar Defender/Firewall/Update/telemetria em massa — proibido pelo requisito de segurança.
- "Debloat" de apps da Store em massa — não é ganho de jogo; o Win11Debloat já faz isso bem.
- Instalação automática de AMD Software / AMD Chipset / NVIDIA App sem WinGet — os fabricantes não oferecem pacote oficial no WinGet (ver §5.4); o app abre a página oficial e confere a instalação depois.
- Overclock, curvas de ventoinha, ajustes de BIOS — fora do alcance seguro de um app Windows.

---

## 5. Pesquisa técnica

> Método: documentação oficial (Microsoft Learn/Support, AMD, NVIDIA, Intel) > testes comparativos publicados > relatos de comunidade. Projetos estudados: **WinUtil** (Chris Titus), **Win11Debloat**, **O&O ShutUp10++**, **Autoruns**.
> Limitação honesta: esta pesquisa foi feita a partir do meu conhecimento das fontes, não de testes nesta máquina. Na Fase 5, cada ajuste terá a fonte conferida de novo e citada nos metadados do próprio tweak; nenhum entra sem isso.

### 5.1 O que os projetos existentes ensinam

| Projeto | Útil para nós | Rejeitado |
|---------|---------------|-----------|
| WinUtil | catálogo WinGet por categoria; cada tweak tem "undo"; plano Ultimate Performance como opção | colocar dezenas de serviços em "Manual"; tweaks de rede/latência sem medição |
| Win11Debloat | remoção seletiva com lista visível antes de executar | foco em privacidade/debloat, não desempenho |
| O&O ShutUp10++ | UI com estado atual × recomendado por item, classificação por risco | escopo é privacidade |
| Autoruns | inventário de inicialização (Run keys, pasta Startup, tarefas agendadas, serviços) | — (é o modelo do nosso gerenciador de inicialização; só desativamos via mecanismo do Windows, nunca apagamos) |

### 5.2 Otimizações — classificação

Legenda: ✅ Comprovado · 🔧 Dependente de hardware · 🎮 Dependente de jogo · ➖ Sem benefício consistente · ⛔ Desaconselhado

| Ajuste | Classe | Explicação técnica / evidência | Compatibilidade e riscos | Aplicar → Reverter |
|---|---|---|---|---|
| **Frequência do monitor no máximo** | ✅ | Erro mais comum após formatar: Windows sobe a 60 Hz. | Qualquer. | Detectar modo máximo via `EnumDisplaySettings` e orientar/alterar → valor anterior. |
| **XMP/EXPO ativo** | ✅ | RAM em JEDEC (ex.: 4800 vs 6000 MT/s) perde FPS mensurável. | Só detecta (`ConfiguredClockSpeed` < `Speed`); muda na BIOS. | Recomendação no Dashboard; nada a reverter. |
| **Game Mode ligado** | ✅ | Microsoft: prioriza o jogo e suprime Update/notificações durante o jogo. Padrão já é ligado. | Win10/11. | `HKCU\Software\Microsoft\GameBar\AutoGameModeEnabled=1` → original. |
| **Gravação em segundo plano (Game DVR) desligada** | ✅ | "Gravar o que aconteceu" mantém o encoder de vídeo ativo continuamente. Microsoft a lista como opção a desligar para desempenho. | Perde clipes retroativos. | `HKCU\...\GameDVR\AppCaptureEnabled=0` + `HKCU\System\GameConfigStore\GameDVR_Enabled=0` → originais. |
| **Inicialização com o Windows enxuta** | ✅ | Menos processos residentes = menos CPU/RAM em segundo plano. | O usuário escolhe item a item. | Desativar via `StartupApproved` (mesmo mecanismo do Gerenciador de Tarefas) → reativar. |
| **TRIM ativo / otimização agendada de SSD** | ✅ | Windows envia retrim pelo "Otimizar unidades". Verificar `fsutil behavior query DisableDeleteNotify = 0`. | SSD. | Só corrige se desativado → original. |
| **Arquivo de paginação gerenciado pelo sistema** | ✅ | Desativar pagefile causa falhas de commit em jogos que reservam muita memória. | Qualquer. | Recomendar "gerenciado pelo sistema"; nunca desativar. |
| **HAGS** | 🔧 | DirectX Dev Blog: GPU gerencia sua própria fila de memória de vídeo. Ganho pequeno/variável; **obrigatório para Frame Generation do DLSS 3+**. | Win10 2004+, WDDM 2.7+, GPU suportada. Requer reinício. | `HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers\HwSchMode=2` → original. |
| **VRR do Windows** | 🔧 | Estende VRR para jogos DX11/12 que não o suportam nativamente. | Monitor G-SYNC/FreeSync + driver. | `HKCU\Software\Microsoft\DirectX\UserGpuPreferences\DirectXUserGlobalSettings` (`VRROptimizeEnable=1`) → original. |
| **Otimizações para jogos em janela** | ✅ (Win11) | Usa flip model em jogos DX10/11 em janela/borderless: menor latência, habilita Auto HDR/VRR. | **Só Windows 11 22H2+**. Indisponível no Win10 19045. | Mesma chave (`SwapEffectUpgradeEnable=1`) → original. |
| **Preferência de GPU por app** | 🔧 | Só relevante com GPU integrada + dedicada. | Notebooks/iGPU ativa. | `UserGpuPreferences\<exe>=GpuPreference=2;` → remover. |
| **Plano de energia** | 🔧 | Em CPUs modernas, Balanced ≈ High Performance em FPS. **AMD Ryzen X3D (dual-CCD) depende do plano Balanced** para o driver 3D V-Cache Performance Optimizer estacionar o CCD certo. | X3D: manter Balanced. Intel/AMD comum: High Performance é opção, com mais consumo/temperatura. | `powercfg /setactive` → GUID anterior. |
| **Ultimate Performance** | ➖ | Criado para workstations (latência de micro-gestão de energia). Sem ganho de FPS documentado sobre High Performance. ⛔ em X3D. | Desktop. | `powercfg /duplicatescheme e9a42b02-...` → apagar esquema e voltar ao anterior. |
| **USB Selective Suspend off** | 🔧 | Evita que dispositivos USB entrem em suspensão (relatos de travadas/desconexões de periféricos). Não aumenta FPS. | Desktop ok; notebook gasta mais bateria. | `powercfg` subgrupo USB `48e6b7a6-...` = 0 → original. |
| **PCIe Link State Power Management off** | 🔧 | ASPM economiza energia em links PCIe; desligado elimina latência de saída do estado. High Performance já desliga. Ganho em FPS não comprovado. | Desktop. | `powercfg` `SUB_PCIEXPRESS ASPM` = 0 → original. |
| **Estado mínimo do processador 100%** | 🔧 | Impede redução de clock; boost moderno já reage em ms. Mais calor/consumo. | Desktop. | `powercfg PROCTHROTTLEMIN` → original. |
| **Economia de energia da placa de rede** | 🔧 | "Energy Efficient Ethernet"/"Permitir desligar o dispositivo" pode causar quedas de link. | Depende do driver da NIC. | Propriedade avançada do adaptador → original. |
| **VBS / Memory Integrity (HVCI)** | 🔧 + risco | Microsoft Support reconhece impacto em jogos e documenta como desligar. Testes publicados: ~0–10%, pior em CPUs sem MBEC/GMET (Intel < 7ª ger., AMD < Zen 2). **Reduz proteção contra drivers maliciosos**; alguns anti-cheats exigem recursos de segurança. | **Nunca automático.** Só no Avançado, com aviso, confirmação explícita e reinício. | `HKLM\...\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity\Enabled` → original. Se VBS vem de política/UEFI lock, só informa. |
| **CPU/Core Parking desligado** | ⛔ em X3D, ➖ demais | Windows já desestaciona núcleos sob carga. Em X3D, desligar quebra a escolha do CCD com V-Cache. | — | Não implementado como "aplicar"; só exibe estado. |
| **HPET (`bcdedit useplatformclock`)** | ⛔ forçar | Forçar HPET como relógio **piora** desempenho (chamadas ao timer mais caras). Desativar HPET no Gerenciador de Dispositivos: sem ganho consistente. | — | Único ajuste: **se** `useplatformclock` estiver definido (resíduo de tweak antigo), oferecer remover (`bcdedit /deletevalue`), com backup `bcdedit /export` e confirmação. |
| **`disabledynamictick`** | ➖ | Sem evidência consistente de ganho; aumenta consumo. | — | Não implementado; detecta e oferece remover se presente. |
| **Timer Resolution** | 🎮 / ➖ | Desde o Win10 2004, `timeBeginPeriod` é por processo; jogos que precisam já pedem 1 ms. Win11 ignora pedidos de janelas minimizadas. Forçar global (`GlobalTimerResolutionRequests`) não tem ganho consistente. | — | Não implementado; documentado. |
| **MMCSS (`SystemResponsiveness`, `NetworkThrottlingIndex`, tarefa "Games")** | ➖ | Afeta agendamento de tarefas multimídia registradas; jogos raramente se registram no MMCSS. Testes não mostram ganho. | — | Não implementado. |
| **`Win32PrioritySeparation`** | ➖ | Padrão (2) já favorece a janela em primeiro plano. | — | Não implementado. |
| **Prioridade de processo fixa (IFEO `CpuPriorityClass`)** | 🎮 | Pode ajudar jogos CPU-bound com muito ruído em segundo plano; anti-cheats podem bloquear/estranhar. | Por jogo, opcional. | Chave IFEO do exe → apagar. P2. |
| **Desativar serviços em massa** | ⛔ | Ganho não mensurável; quebra recursos (impressão, Bluetooth, Store, Xbox/anti-cheat). | — | Não implementado. Só lista serviços de terceiros e o usuário decide. |
| **Fullscreen Optimizations off** | 🎮 | Em alguns jogos antigos resolve stutter; na maioria não muda nada. | Por exe. | Flag `DISABLEDXMAXIMIZEDWINDOWEDMODE` em `AppCompatFlags\Layers` → remover. P2. |
| **Efeitos visuais "melhor desempenho"** | ➖ | Não afeta FPS do jogo (DWM é ignorado em tela cheia exclusiva/flip independente). Só ajuda PCs fracos no desktop. | — | Opcional, `HKCU` → original. |
| **Desativar Nagle (`TcpAckFrequency`, `TCPNoDelay`)** | ➖ | A maioria dos jogos online usa UDP ou já define `TCP_NODELAY`. | — | Não implementado. |
| **Desativar TCP Auto-Tuning** | ⛔ | Reduz throughput de downloads; zero efeito em latência de jogo. | — | Não implementado; diagnóstico mostra o estado e avisa se estiver desativado. |
| **Trocar DNS (Cloudflare/Google)** | ➖ para jogo | DNS só afeta resolução de nomes, não o ping do jogo. Pode melhorar navegação/privacidade. | Qualquer. | Oferecido como utilitário, sem promessa de FPS/ping → DNS anterior (ou DHCP). |
| **Limpar cache de shaders** | 🎮 | Resolve corrupção/stutter após troca de driver; causa recompilação (stutter temporário). | Qualquer. | Pré-visualização + aviso; não há "reverter" (cache se recria). |

### 5.3 Perfis (Módulo G)

| Perfil | Conteúdo |
|--------|----------|
| **Balanced** | Somente ✅ que não reduzem segurança: Game Mode, monitor no máximo, TRIM, pagefile gerenciado, recomendações de XMP. |
| **Gaming** | Balanced + Game DVR off, otimizações de janela (Win11), HAGS/VRR se compatíveis, plano de energia adequado à CPU, USB Suspend/PCIe ASPM off em desktop, revisão de inicialização. |
| **Extreme** | Abre a lista de 🔧/🎮 avançados **desmarcados**; usuário escolhe um a um. VBS/HVCI exige confirmação extra separada. |

Fluxo de todo perfil: diagnóstico → lista de mudanças (atual × novo, risco, reinício) → desmarcar → ponto de restauração + journal → confirmar → aplicar item a item → relatório.

### 5.4 Catálogo de instalação (IDs WinGet candidatos)

IDs a validar na Fase 3 com `winget show --id <ID> --exact` (publisher e URL do instalador conferidos; o que não bater sai do catálogo).

| Categoria | App | ID WinGet |
|---|---|---|
| Comunicação | Discord | `Discord.Discord` |
| | TeamSpeak | `TeamSpeakSystems.TeamSpeakClient` (validar versão 3/5/6) |
| Navegadores | Chrome / Firefox | `Google.Chrome` / `Mozilla.Firefox` |
| Gaming | Steam | `Valve.Steam` |
| | Epic Games | `EpicGames.EpicGamesLauncher` |
| | Riot Client | validar (pacotes Riot no WinGet variam por jogo) |
| | Battle.net | `Blizzard.BattleNet` (instalador exige `--location` em alguns casos) |
| | Ubisoft Connect | `Ubisoft.Connect` |
| Drivers | Logitech G HUB | `Logitech.GHUB` |
| | Intel DSA | `Intel.IntelDriverAndSupportAssistant` (só se CPU/GPU Intel) |
| | NVIDIA App / AMD Software / AMD Chipset | **sem pacote oficial confiável** → abrir página oficial (nvidia.com / amd.com) e detectar a instalação depois. Mostrado só para o fabricante detectado. |
| Ferramentas | 7-Zip, WinRAR, Everything, PowerToys | `7zip.7zip`, `RARLab.WinRAR`, `voidtools.Everything`, `Microsoft.PowerToys` |
| | HWiNFO64, CPU-Z, GPU-Z | `REALiX.HWiNFO`, `CPUID.CPU-Z`, `TechPowerUp.GPU-Z` |
| | Afterburner, RTSS | `Guru3D.Afterburner`, `Guru3D.RTSS` |
| | CrystalDiskInfo, CapFrameX | `CrystalDewWorld.CrystalDiskInfo`, `CXWorld.CapFrameX` |
| Componentes | VC++ 2015+ x64/x86 | `Microsoft.VCRedist.2015+.x64`, `Microsoft.VCRedist.2015+.x86` |
| | DirectX End-User Runtime | `Microsoft.DirectX` |
| | .NET Desktop Runtime | `Microsoft.DotNet.DesktopRuntime.8` / `.10` |

Garantias: catálogo é **allowlist** embutida no exe; só `--source winget` (repositório oficial da Microsoft, com hash SHA-256 por manifesto); `--exact --id`; nenhum download fora do WinGet. Instaladores que não aceitam modo silencioso aparecem como "interativo" e o app espera o término.

### 5.5 Rede, limpeza e benchmark — como cada item será medido de verdade

- **Latência/perda/jitter:** `System.Net.NetworkInformation.Ping` em série (ex.: 100 pacotes) para gateway, 1.1.1.1 e host escolhido.
- **MTU:** busca binária com `Ping` + `DontFragment`.
- **Velocidade do link:** `NetworkInterface.Speed`; teste de internet (P2) contra endpoint público de speed test.
- **Conexões por processo:** `GetExtendedTcpTable`/`UdpTable` (mostra quem conecta; banda por processo exige ETW → P2, se valer a pena).
- **TCP/IP:** leitura de `netsh int tcp show global` (somente diagnóstico).
- **Limpeza:** `%TEMP%`, `C:\Windows\Temp`, caches D3D (`%LOCALAPPDATA%\D3DSCache`), NVIDIA (`DXCache`, `GLCache`), AMD (`DxCache`, `DxcCache`, `VkCache`); limpeza de componentes do Update via `DISM /StartComponentCleanup`. Sempre lista arquivos + tamanho antes; arquivos em uso são pulados. Nunca toca em Documentos, saves, pastas de jogos.
- **Integridade:** `sfc /scannow`, `DISM /Online /Cleanup-Image /ScanHealth|RestoreHealth` com saída ao vivo.
- **SSD:** `MSFT_PhysicalDisk.HealthStatus` + `MSFT_StorageReliabilityCounter` (temperatura, desgaste, horas — exige admin); SMART completo → botão para abrir CrystalDiskInfo.
- **Benchmark:** PresentMon 2.x (`--process_name jogo.exe --timed N --output_file x.csv`) baixado da release oficial do GitHub (GameTechDev) com hash fixado. Métricas calculadas: FPS médio, 1% low e 0,1% low (definição exibida na tela: percentil 99/99,9 do frametime), gráfico de frametime. Temperaturas/frequências/uso via HWiNFO Shared Memory (se ativado pelo usuário). **LatencyMon** não tem automação → só botão para abrir. Comparativo antes/depois mostra diferença e alerta quando ela é menor que a variação entre execuções (ex.: < 3 execuções ou diferença dentro do ruído = "inconclusivo").

---

## 6. Perfil "Meu Setup" (Módulo J)

```json
{
  "schemaVersion": 1,
  "name": "PC de jogos",
  "apps": ["Valve.Steam", "Discord.Discord", "Microsoft.VCRedist.2015+.x64"],
  "tweaks": [
    { "id": "gamebar.gamedvr.off", "enabled": true },
    { "id": "power.usb-selective-suspend.off", "enabled": true }
  ],
  "dns": { "preset": "cloudflare" }
}
```

Validação na importação: schema estrito, IDs de app só do catálogo, IDs de tweak só dos registrados; campos desconhecidos descartados. Nenhum campo para senha/token existe. Ao importar: diff contra o PC atual → mostra "a instalar / a configurar / já OK".

---

## 7. Plano de implementação

| Fase | Entrega verificável | Depende de |
|------|---------------------|-----------|
| **2 — Estrutura** | Solução compila; janela escura com sidebar e as 11 telas navegáveis (telas futuras mostram "em breve", sem botões mortos); log Serilog gravando; detecção de admin e botão "reabrir como admin". | SDK .NET 10 instalado |
| **3 — Instalações** | Catálogo validado, detecção de instalado, instalar/atualizar em lote com status por item, cancelamento entre itens, log de erros; aviso e link se WinGet ausente. | Fase 2; WinGet (App Installer) para testar |
| **4 — Diagnóstico** | Tela Hardware completa; Dashboard com recomendações (refresh rate, XMP, driver, disco). | Fase 2 |
| **5 — Otimizações** | `ITweak`, tipos declarativos, ChangeJournal, aplicar/restaurar individual/categoria/tudo, detecção de alteração externa, Histórico, export/import de backup; tweaks básicos e depois avançados da tabela §5.2. Testes do journal. | Fases 2, 4 |
| **6 — Manutenção** | Limpeza com pré-visualização, SFC/DISM, ferramentas de rede, saúde do SSD. | Fase 5 (DNS usa journal) |
| **7 — Perfis** | Balanced/Gaming/Extreme com tela de revisão; Meu Setup salvar/carregar/duplicar/exportar/importar. | Fases 3, 5 |
| **8 — Benchmark** | PresentMon + cálculo de métricas (com testes), HWiNFO, comparativo e relatório. | Fase 2 |
| **9 — Finalização** | `.exe` single-file publicado, `docs/USO.md`, revisão de erros. | todas |

Cada fase termina com: build sem erros, testes passando, e o app aberto e conferido na tela.

### Riscos conhecidos

- **Esta máquina é Windows 10 sem WinGet.** Para testar a Fase 3 é preciso instalar o "App Installer" da Microsoft Store. Recursos exclusivos do Win11 aparecerão como "incompatível" aqui — o que é o comportamento correto.
- **Windows 10 está fora de suporte desde out/2025.** O app funciona nele, mas os ajustes de Win11 só podem ser validados de fato num Win11.
- Saída do WinGet CLI não tem percentual confiável → progresso por item é por **estado** (na fila / baixando / instalando / concluído / falhou), não barra de %. A API COM daria %, ao custo de muito mais código; fica como melhoria futura.
- Assinatura de código: um `.exe` não assinado gera alerta do SmartScreen na primeira execução.
