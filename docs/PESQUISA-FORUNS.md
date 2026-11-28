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

## Fase 2 — pesquisa adicional (28/11/2026)

Segunda rodada, focada no que a primeira não cobriu: recursos de energia/segundo plano, indexação, rede e o impacto real da VBS/HVCI com números mais precisos.

### Recomendo implementar

| # | Dica | Evidência | Classificação | Como entraria |
|---|---|---|---|---|
| 10 | **Excluir o SSD de jogos da indexação do Windows Search** | Recurso oficial do Windows (a mesma caixa "Permitir que os arquivos deste disco tenham seu conteúdo indexado..." nas Propriedades do disco); reduz carga de disco/CPU em segundo plano. Sem benchmark de FPS, mas faz sentido direto para um SSD que só guarda jogos — você não precisa pesquisar dentro deles pelo menu Iniciar. | Dependente de hardware | Confirmei neste PC que dá para ler e mudar isso por código (`Win32_Volume.IndexingEnabled`, a mesma propriedade que a tela do Windows usa). Entraria em Limpeza, por disco, reversível. |
| 11 | **Desligar o compartilhamento de atualizações entre PCs (Delivery Optimization)** | Mecanismo oficial do Windows Update: por padrão, o Windows pode enviar os bytes de atualização já baixados para o PC de outras pessoas pela internet, consumindo upload mesmo fora de casa. Documentado pela própria Microsoft (`DODownloadMode`); reclamações de usuários sobre banda consumida são reais, não é tweak de fórum. | Comprovado (mecanismo), situacional (ganho em jogo online depende da sua rede) | Mesmo padrão de "Pausar Windows Update": chave de política oficial, não é bypass. Entraria na aba Segurança, ao lado do Windows Update. Neste PC a política não está configurada (padrão: ligado). |
| 12 | **Mostrar Interrupt Moderation e Receive Side Scaling da placa de rede** | Doc da Microsoft: moderação de interrupção troca CPU por latência; RSS ajuda taxa de transferência, não latência. Sem recomendação de valor único — depende do adaptador. | Dependente de hardware | Só leitura, reaproveitando a lista de "opções avançadas do driver" que a tela Rede já mostra (hoje só economia de energia). Confirmado neste PC: a placa Realtek expõe os dois ("Moderação de Interrupção": Ativado, "Receber Side Scaling": Ativado). |
| 13 | **Números mais precisos para o aviso da HVCI** | Tom's Hardware (2021, Intel 11ª geração e Ryzen 5000): impacto médio de 4–5%, picos de 7–8% em jogos específicos; cai bastante em CPUs com MBEC. PCWorld mediu bem menos (até 6% no pior caso). Um usuário relatou 15–18% em jogos específicos. | Já implementado (`advanced.hvci-off`) | Só atualizar o texto do aviso já existente com esses números, sem criar ajuste novo. |

### Situacional / não recomendo como ajuste ativo

| Dica | Por quê |
|---|---|
| **Power Throttling / Efficiency Mode (EcoQoS)** | É por processo, e o Modo de Jogo já evita que o jogo em primeiro plano seja afetado. Sem benchmark de FPS encontrado; o uso típico é para apps em segundo plano, não para o jogo. |
| **Desativar o SysMain/Superfetch** | Fontes dizem que o Windows já lida bem com isso em SSD/NVMe e que não é necessário desativar; sem ganho de FPS mostrado, só evita picos de disco/CPU em casos raros. |
| **NTFS: desativar timestamp de último acesso e nomes 8.3** | Reduz escrita no SSD, mas uma das próprias fontes que recomenda o ajuste diz que ele "não vai aumentar o FPS, transformar o tempo de boot, nem fazer um SSD NVMe rápido parecer fundamentalmente diferente". |
| **Aumentar o TdrDelay (tempo antes do Windows reiniciar um driver de vídeo travado)** | É correção de sintoma para travamentos em cálculos longos de GPU (ex.: compilação de shaders), não ganho de desempenho. Útil só se você tiver esse problema específico. |
| **"Agendamento do processador: Programas" em Configurações avançadas do sistema** | Confirma o que já está classificado: é a mesma chave do registro (`Win32PrioritySeparation`) que o item "Win32PrioritySeparation" já cobre como sem benefício consistente. Nenhuma novidade aqui. |

## Fontes (Fase 2)

- Power Throttling — [TweakTown](https://www.tweaktown.com/guides/11436/windows-11-is-secretly-throttling-your-apps-heres-how-to-catch-it/index.html), [Microsoft Q&A](https://learn.microsoft.com/en-us/answers/questions/2224687/how-do-i-permanently-disable-efficiency-mode-that)
- SysMain/Superfetch — [Winbuzzer](https://winbuzzer.com/2024/01/02/windows-10-how-to-disable-enable-prefetch-and-superfetch-xcxwbt/), [Eleven Forum](https://www.elevenforum.com/t/does-disabling-sysmain-superfetch-make-any-sense-with-an-nvme-system-drive.6625), [PC Gamer](https://www.pcgamer.com/what-is-windows-service-host-superfetch-and-how-do-you-fix-it)
- Indexação do Windows Search — [Microsoft: Troubleshoot Windows Search performance](https://learn.microsoft.com/en-us/troubleshoot/windows-client/shell-experience/windows-search-performance-issues), [Microsoft: Indexing in Windows FAQ](https://support.microsoft.com/windows/indexing-in-windows-faq-da061c83-af6b-095c-0f7a-4dfecda4d15a)
- Delivery Optimization — [Microsoft Support](https://support.microsoft.com/help/4040227), [Tom's Guide](https://tomsguide.com/computing/windows-is-using-your-internet-to-update-other-peoples-pcs-disable-this-hidden-setting-to-speed-up-your-connection), [Microsoft Learn: Delivery Optimization reference](https://learn.microsoft.com/en-us/windows/deployment/do/waas-delivery-optimization-reference)
- TdrDelay — [Adobe](https://experienceleague.adobe.com/en/docs/substance-3d-painter/using/technical-support/technical-issues/gpu-issues/gpu-drivers-crash-with-long-computations-tdr-crash), [Dell](https://www.dell.com/support/kbdoc/en-us/000156216/troubleshooting-the-timeout-detection-and-recovery-feature-within-windows)
- NTFS (timestamp/8.3) — [Microsoft: fsutil behavior](https://learn.microsoft.com/windows-server/administration/windows-commands/fsutil-behavior), [FinalBoss](https://finalboss.io/windows-11-ntfs-8-3-disable-tweak-safe-test-plan-and-risks)
- Agendamento do processador — [Acer](https://blog.acer.com/en/discussion/4272/how-to-prevent-cpu-stutter-while-gaming), [HP](https://www.hp.com/sg-en/tech-takes/gaming/how-to/how-to-optimize-gaming-pc-disable-background-services.html)
- Rede (RSS/Interrupt Moderation) — [Microsoft: Performance tuning network adapters](https://learn.microsoft.com/previous-versions/dn567662(v=vs.85)), [pesquisa comunitária djdallmann](https://djdallmann.github.io/GamingPCSetup/CONTENT/RESEARCH/NETWORK)
- VBS/HVCI (números) — [Tom's Hardware: Benchmarked](https://www.tomshardware.com/news/windows-11-gaming-benchmarks-performance-vbs-hvci-security), [PCWorld](https://www.pcworld.com/article/541137/tested-does-the-windows-11-nuke-gaming-performance.html)
- Game Mode — [PC Gamer: Game Mode tested](https://www.pcgamer.com/windows-10-game-mode-tested), [PCWorld](https://www.pcworld.com/article/406291/tested-windows-10s-game-mode-makes-unplayable-games-playable-sometimes.html)

## Fase 3 — a pedido do usuário: "não ligo se o Windows ficar feio" (28/11/2026)

A Fase 2 tinha concluído que "Opções de Desempenho > Ajustar para obter um melhor desempenho" não funciona mais no Windows atual, testando apenas as chamadas SystemParametersInfo (SPI_SETUIEFFECTS e SPI_SETDRAGFULLWINDOWS). **Essa conclusão estava incompleta.** Reaberta a pedido do usuário, encontrei e testei o mecanismo real.

### Corrigido e implementado

| Item | O que mudou |
|---|---|
| **Efeitos visuais: melhor desempenho** | A própria caixa de diálogo não grava pelas chamadas SPI individuais — ela grava direto em `UserPreferencesMask` (`HKCU\Control Panel\Desktop`), um valor binário com formato documentado pela Microsoft (TechNet), embora o significado de cada bit não seja publicado oficialmente. Usei o valor exato que a ferramenta WinUtil (Chris Titus Tech) grava para "Best Performance" (`90 12 03 80 10 00 00 00`), já replicado por várias fontes da comunidade. **Testei neste PC:** escrever esse valor já muda IMEDIATAMENTE a leitura de "mostrar conteúdo ao arrastar" (confirmado via API, sem precisar reiniciar nada); os demais efeitos (sombras, animações, Peek) devem mudar depois de sair da conta e entrar de novo ou reiniciar o Explorer — não forcei isso porque reiniciar o Explorer fecha janelas abertas na hora, e preferi não fazer isso sem avisar. Continua **não aumentando o FPS do jogo** (tela cheia exclusiva ignora o DWM), só deixa o desktop mais simples/leve. |

### Investigado e não recomendo (sem mecanismo confiável ou sem evidência)

| Dica | Por quê não entrou |
|---|---|
| **Aumentar o tamanho do cache de shaders da GPU (painel da NVIDIA)** | Real e com casos confirmados (Borderlands 4, Dragon's Dogma 2) — mas reduz *stutter* específico de alguns jogos, não é ganho geral de FPS, e é uma configuração do **driver da NVIDIA**, não do Windows. Não achei um valor de registro confiável para automatizar; o usuário ajusta isso no Painel de Controle NVIDIA, por jogo, se tiver esse sintoma. |
| **"Preferir desempenho máximo" no painel da NVIDIA, automatizado** | Pesquisei de novo: nenhuma fonte (nem os próprios fóruns de desenvolvedores da NVIDIA) confirma um jeito confiável de automatizar isso no Windows — só existe automação documentada para Linux. |
| **Arquivo de paginação no segundo SSD (o de jogos)** | Consenso forte da comunidade (Tom's Hardware, Microsoft Q&A, ElevenForum): não melhora o desempenho em jogos. O Windows já escolhe o disco certo sozinho — é exatamente o que "system.pagefile-auto" já faz. |
| **Desligar o "write-cache buffer flushing" do disco (Gerenciador de Dispositivos)** | Existe, mas é pensado para SSDs empresariais com capacitor de backup; em um SSD comum arrisca perda de dados numa queda de energia/travamento. Não achei nenhuma evidência de ganho em jogos que justifique esse risco. |
| **Large Address Aware (patch de jogos de 32 bits)** | É patch por executável de jogo, não ajuste do Windows — e cada jogo tem seu próprio risco de incompatibilidade. Fora do escopo de uma ferramenta que mexe no sistema, não nos arquivos dos jogos. |

## Fontes (Fase 3)

- UserPreferencesMask — [TechNet: formato REG_BINARY](https://technet.microsoft.com/library/cc957204), [WinUtil (Chris Titus Tech): valor "Best Performance"](https://winutil.christitus.com/code-reference/tweaks/z--advanced-tweaks---caution/display/)
- Shader cache — [TechSpot: Fix shader compilation stutter](https://www.techspot.com/review/3189-fix-shader-compilation-stutter/), [PC Gamer: Borderlands 4](https://pcgamer.com/hardware/i-fixed-borderlands-4s-stuttering-issue-by-upping-my-shader-cache-size-to-100-gb-which-feels-like-something-i-shouldnt-have-to-do-in-a-well-optimised-game)
- NVIDIA power mode — [fóruns de desenvolvedores NVIDIA](https://forums.developer.nvidia.com/t/how-to-set-power-management-mode-automatically/59396)
- Page file em outro SSD — [Microsoft Learn](https://learn.microsoft.com/en-us/answers/a/6815652), [Tom's Hardware](https://forums.tomshardware.com/threads/installing-a-sata-ssd-for-games-storage-is-it-a-bad-idea-to-set-a-split-page-file-on-your-two-ssds-is-there-any-specific-route-to-take-to-format.3761925)
- Large Address Aware — [UESP Wiki](https://en.uesp.net/wiki/Oblivion_Mod:Large_Address_Aware_Patch)

## Fase 4 — "serviços que, se desligar, melhoram" (28/11/2026)

O usuário lembrava de vídeos recomendando desativar serviços do Windows para ganhar FPS. Pesquisei de novo, com foco em achar evidência real, e também **medi diretamente neste PC**.

### Conclusão: não encontrei nenhum que valha a pena, e a pesquisa confirma isso

| Achado | Fonte / medição |
|---|---|
| **A alegação "desligar 20 serviços aumenta o FPS" é falsa em sistemas modernos** | Um guia cita isso quase palavra por palavra, referenciando um documento (removido) da própria Microsoft sobre o assunto. Bate com o que este projeto já concluiu desde o planejamento original (`info.services`, classificado como Desaconselhado). |
| **O único ganho medido em toda a pesquisa continua sendo a VBS/HVCI** | Já implementado (`advanced.hvci-off`), com aviso de segurança e confirmação explícita. Nenhuma pesquisa nova mudou isso. |
| **SysMain (o alvo mais citado) usa CPU desprezível** | Um usuário de fórum mediu menos de 0,2%. **Medi no seu PC agora:** 0% de CPU no processo que hospeda o SysMain numa amostra de 3 segundos parado. Não há o que ganhar desligando. |
| **"Gaming Services" é documentado pela Microsoft como dependência de alguns jogos** | Guias avisam para nunca desligar por rotina. No seu PC (Windows 10) esse serviço nem existe — é mais um componente do Windows 11/Xbox app. |
| **Risco real, não hipotético: serviços ligados a login/Xbox Live podem impedir conectar a servidores online** | A maioria dos jogos online exige esses serviços rodando para autenticar. O risco de banimento por anti-cheat especificamente não tem evidência nas fontes (BattlEye diz que o pior é ser desconectado, não banido) — mas quebrar o login/conexão é um risco real e comum. |
| **DiagTrack (telemetria)** | É uma questão de privacidade, não de desempenho — nenhuma fonte mede impacto em FPS. |

### Por que não vou implementar

Desativar serviços em massa está explicitamente fora do escopo deste projeto desde o planejamento original: "Não implementar scripts genéricos que desativam dezenas de serviços" e "desativação indiscriminada de serviços" está na lista do que o app nunca faz. A pesquisa desta fase não encontrou nenhuma exceção que justifique abrir uma brecha nessa regra — os vídeos que você viu provavelmente repetem uma recomendação de 2015-2018 (Windows 7/8) que não se sustenta mais.

**O que já existe no app e cobre o que realmente tem evidência:**
- VBS/HVCI desligada (Otimização avançada, com aviso).
- Limite de CPU das varreduras do Defender e apps da Store em segundo plano (que é uma forma segura e reversível de "desligar" atividade em segundo plano, sem mexer em serviço nenhum).
- Programas de inicialização (Limpeza) — a forma correta de reduzir o que roda com o Windows, sem o risco de quebrar um serviço do sistema.

## Fontes (Fase 4)

- [itechguides: 30 Windows 11 services to disable](https://www.itechguides.com/30-windows-11-services-to-disable-for-gaming/) (exemplo do tipo de lista genérica que este projeto evita)
- [Byteryft: Windows 11 services to disable for gaming](https://byteryft.blogspot.com/2026/04/windows-11-services-to-disable-for.html)
- [HP: Optimize gaming PC — disable background services](https://www.hp.com/us-en/shop/tech-takes/how-to-optimize-gaming-pc-disable-background-services)
- [BattlEye FAQ](https://www.battleye.com/support/faq/) (posição oficial sobre desconexão vs. banimento)
- [Digital Trends: VBS/Memory Integrity benchmark](https://digitaltrends.com/?p=3197903)
- [WinUtil (Chris Titus Tech) — Essential Tweaks](https://winutil.christitus.com/dev/tweaks/essential-tweaks/) (usa "Manual", não "Desativado")
- Medição própria neste PC: SysMain em 0% de CPU numa amostra de 3 s.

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
