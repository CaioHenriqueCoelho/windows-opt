# Varredura de fóruns e guias — o que vale implementar

Data: 28/11/2026. Fontes: Reddit/fóruns via buscadores, Blur Busters, TechPowerUp, TechSpot, Tom's Hardware, Guru3D, Microsoft Support, guia PC-Tuning (valleyofdoom) e guias de 2026.

**Padrão encontrado:** a maioria das dicas de fórum é relato pessoal, sem medição. Os poucos dados controlados vêm de reviews (TechPowerUp, TechSpot/Hardware Unboxed, Tom's Hardware) e dos testes de latência da Blur Busters. Guias de 2026 citam ganho total típico de 5–15% numa "otimização completa", e mesmo isso depende muito do ponto de partida.

## Já está na ferramenta (confirmado pela pesquisa)

| Dica comum | Situação no app |
|---|---|
| VBS / Integridade de Memória (HVCI) | Otimização avançada, com aviso de segurança. Microsoft confirma impacto "em alguns cenários". |
| Modo de Jogo, Game DVR, HAGS (+1–3% citado), otimizações de janela | Otimização Windows. |
| Monitor na frequência máxima, XMP/EXPO | Recomendações do Dashboard. |
| Programas de inicialização, debloat | Limpeza e Aplicativos do Windows (com lista protegida — guias alertam que "scripts aleatórios do Reddit" são perigosos). |
| Timer Resolution, HPET, Nagle, serviços em massa | Classificados como sem benefício/desaconselhados — a pesquisa só trouxe relatos isolados (ex.: "10–20% desativando HPET" de um único usuário, sem metodologia). |

## Candidatos novos

### Recomendo implementar — ✅ implementados em 28/11/2026

| # | Dica | Evidência | Classificação | Como entraria no app | Neste PC |
|---|---|---|---|---|---|
| 1 | **Receita G-SYNC/FreeSync da Blur Busters**: VRR ligado + V-Sync **ligado no driver** + limite de FPS ~3 abaixo da frequência (ou Reflex). | Medições de latência da Blur Busters (G-SYNC 101), atualizadas em 2026. É a dica com melhor evidência da varredura. | Comprovado | Cartão no Dashboard por monitor com o limite já calculado (ex.: 360 Hz → 357 FPS) e o caminho no painel NVIDIA/AMD. Só orientação: alterar o painel da NVIDIA exigiria ferramentas não oficiais. | Monitor de 360 Hz → limite sugerido 357 FPS. |
| 2 | **Desligar aceleração do mouse** ("Aumentar precisão do ponteiro"). | Comportamento documentado: curva não linear prejudica memória muscular. Jogos com *raw input* já ignoram. | Dependente de jogo | Otimização Windows → Gaming (HKCU, sem admin, reversível), aplicado na hora via `SystemParametersInfo`. | **Ligada** hoje (MouseSpeed=1). |
| 3 | **Resizable BAR / Smart Access Memory**. | TechPowerUp (22 jogos): média +2–4%, até ~20% em alguns; TechSpot viu quedas pontuais. NVIDIA ativa por jogo (whitelist). | Dependente de jogo | Detecção no Dashboard/Hardware (NVIDIA via `nvidia-smi`: BAR1 > 256 MB = ativo) e recomendação de ativar "Above 4G Decoding + Re-Size BAR" na BIOS se desligado. | **Já ativo** (BAR1 = 8 GB). |
| 4 | **DDU (Display Driver Uninstaller)** para reinstalação limpa do driver de vídeo. | Consenso de fabricantes (NZXT, Riot): para trocar de GPU ou problemas persistentes após atualizar driver — **não** em toda atualização. | Dependente de hardware | Catálogo de Instalações → Ferramentas (`Wagnardsoft.DisplayDriverUninstaller`, confirmado no WinGet) com nota de quando usar. | — |

### Vale considerar (benefício situacional)

| # | Dica | Evidência | Classificação | Observação |
|---|---|---|---|---|
| 5 | **Desativar Virtual Machine Platform (VMP)** | Microsoft lista junto com a HVCI como possível perda em jogos. | Dependente de hardware | **Quebra WSL/máquinas virtuais.** Este PC tem Ubuntu no WSL — o app teria de detectar e avisar. Entraria em Otimização avançada, desmarcado. |
| 6 | **Windows 11 24H2+ em Ryzen** | Hardware Unboxed: +10–11% (Zen 4/5) de 23H2→24H2; KitGuru: +5% no 7800X3D (otimização de *branch prediction*). | Comprovado (Zen 4/5) | Recomendação no Dashboard. Para Zen 3 (seu 5800X3D) não achei medição dedicada. |
| 7 | **SMT (Hyper-Threading) desligado** | Efeito pequeno e por jogo; alguns relatam menos stutter (Elden Ring), outros perda de 1% low (TechSpot). | Dependente de jogo | Só informativo no Hardware/Dashboard. **Seu 5800X3D está com SMT desligado** (8 threads em vez de 16) — vale confirmar se foi intencional. |
| 8 | **Desligar hibernação** (`powercfg /h off`) | Libera o arquivo de hibernação (≈ 40% da RAM, ~13 GB com 32 GB) no SSD do sistema; desliga também a Inicialização Rápida. | Comprovado (espaço) | Sem ganho de FPS. Opção em Limpeza/Sistema. |
| 9 | **Desligar Inicialização Rápida** | ASUS/HP/Microsoft: resolve problemas de driver após atualizações; custa tempo de boot. | Dependente de hardware | Só como solução de problemas, não como otimização. |

### Classificar como "não aplicável" (sem evidência ou arriscado)

| Dica | Por quê |
|---|---|
| Modo MSI para GPU/placa de rede | Só relatos; "testes" encontrados têm resultados vazios. O driver NVIDIA redefine a chave a cada instalação. Entraria só como item classificado. |
| Desativar mitigações Spectre/Meltdown | Um relato de menos input lag num PC antigo; **reduz a segurança do processador**. Desaconselhado. |
| Desativar DWM / truques de registro de latência | Frágeis (Windows desfaz no boot) e descritos como "placebo enorme" nos próprios fóruns. |
| Plano Ultimate Performance / "modo jogo" secreto do 25H2 | Afirmações sem fonte da Microsoft. Já classificado. |
| Exclusões do Defender para pastas de jogos | Troca segurança por ganho não medido. |

## Ordem sugerida

1. Receita G-SYNC/FreeSync no Dashboard (maior evidência, zero risco).
2. Aceleração do mouse (simples, reversível, afeta você hoje).
3. DDU no catálogo + detecção de Resizable BAR.
4. VMP (com detecção de WSL), hibernação, recomendação 24H2 para Ryzen, SMT informativo.
5. Itens classificados: MSI mode e mitigações de CPU.

## Fontes

- Blur Busters — [G-SYNC 101: Optimal Settings](https://www.blurbusters.com/gsync/gsync101-input-lag-tests-and-settings/14/), [Ceiling vs. FPS Limit](https://www.blurbusters.com/gsync/gsync101-input-lag-tests-and-settings/5/), [fórum: DWM e input lag](https://forums.blurbusters.com/viewtopic.php?p=53876), [HPET on vs off](https://forums.blurbusters.com/viewtopic.php?p=93174)
- Microsoft — [Options to optimize gaming performance in Windows 11](https://support.microsoft.com/en-us/topic/a255f612-2949-4373-a566-ff6f3f474613), [Optimizations for windowed games](https://support.microsoft.com/en-us/topic/3f006843-2c7e-4ed0-9a5e-f9389e535952), [High-definition mouse movement (raw input)](https://docs.microsoft.com/windows/win32/dxtecharts/taking-advantage-of-high-dpi-mouse-movement), [Fast startup](https://support.microsoft.com/en-us/help/3211190)
- Resizable BAR — [TechPowerUp: 22 jogos](https://techpowerup.com/review/nvidia-pci-express-resizable-bar-performance-test), [TechSpot](https://www.techspot.com/review/2234-nvidia-resizable-bar/), [Tom's Hardware](https://www.tomshardware.com/news/resizable-bar-intel-z490-motherboard-benchmarks), [Guru3D](https://www.guru3d.com/review/pcie-resizable-bar-performance-amd-and-nvidia-benchmarks/)
- Ryzen e 24H2 — [TechSpot/HUB](https://www.techspot.com/review/2888-ryzen-9700-vs-7700-windows-24h2/), [Tom's Hardware](https://www.tomshardware.com/pc-components/cpus/ryzen-cpus-receive-a-performance-bump-with-the-windows-11-24h2-release-preview-version), [PCGH (resumo KitGuru)](https://www.pcgameshardware.de/Ryzen-7-9700X-CPU-280545/News/Mehr-Gaming-Performance-durch-Windows-Update-1454502/)
- SMT — [TechPowerUp: Zen 5 sem SMT](https://techpowerup.com/review/amd-ryzen-9-9700x-performance-smt-disabled), [TechSpot: Ryzen 9 SMT on vs off](https://www.techspot.com/review/1882-ryzen-9-smt-on-vs-off/), [AVSIM: 5800X3D](https://www.avsim.com/forums/topic/632496-5800x3d-smt-on-or-off/)
- Mouse — [How-To Geek](https://www.howtogeek.com/321763/what-is-enhance-pointer-precision-in-windows/), [Tom's Hardware](https://www.tomshardware.com/faq/id-1953585/completely-turn-mouse-acceleration-windows.html)
- DDU — [Riot Games Support](https://support.riotgames.com/riot/performance/display-driver-uninstaller-ddu), [NZXT](https://nzxt.com/blogs/news/clean-install-gpu-drivers-ddu), [Guru3D](https://www.guru3d.com/files-details/display-driver-uninstaller-download.html)
- MSI mode / tweaks — [valleyofdoom/PC-Tuning](https://github.com/valleyofdoom/PC-Tuning), [TechPowerUp fórum](https://techpowerup.com/forums/goto/post?id=4381859), [Byteryft (teste incompleto)](https://byteryft.blogspot.com/2026/04/do-windows-tweaks-really-work-full-test.html), [Overclock.net](https://www.overclock.net/threads/win-10-1909-bcdedit-set-useplatformtick-yes-causes-input-lag.1742922/page-5)
- Fast Startup — [ASUS](https://www.asus.com/us/support/FAQ/1045548/), [Guiding Tech](https://www.guidingtech.com/common-fast-startup-issues-and-when-and-how-to-disable-it/)
- Guias gerais 2026 — [Windows Central (21 tweaks)](https://www.windowscentral.com/microsoft/windows-11/my-top-21-ways-to-improve-windows-11-to-increase-gaming-performance-without-hardware-upgrade), [GamerHardware](https://gamerhardware.org/optimize-windows-11-gaming/), [TechRadar: dicas que não funcionam](https://techradar.com/news/software/operating-systems/10-windows-speed-tips-that-don-t-work-686087/2), [Linus Tech Tips](https://linustechtips.com/topic/1583530-what-tweaks-do-you-use-to-get-better-fps/)
