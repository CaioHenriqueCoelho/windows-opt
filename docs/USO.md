# Gaming Setup Manager — Guia de uso

Versão 1.2.0 · Windows 10/11 x64

## Instalação

Não precisa instalar. Copie `GamingSetupManager.exe` (pasta `publish/`) para qualquer lugar — de preferência **fora do SSD que você formata** (ex.: no outro SSD ou num pendrive) — e execute.

- O Windows pode mostrar o aviso do SmartScreen na primeira vez porque o executável não é assinado digitalmente: **Mais informações → Executar assim mesmo**.
- O app abre como **usuário comum**. Quando algo precisar de administrador, ele oferece reabrir com UAC (ou use **Configurações → Reabrir como administrador**).
- Instalações usam o **WinGet** (já vem no Windows 10/11 atualizado como "Instalador de Aplicativo"). Se faltar, a tela Instalações mostra o botão para abrir a Microsoft Store.

## Roteiro depois de cada formatação

1. **Antes de formatar:** em **Meu Setup**, crie um perfil com **Criar a partir deste PC** e clique **Exportar**. Guarde o `.json` fora do SSD de jogos. Em **Histórico**, use **Exportar backup** se quiser guardar também o registro de alterações.
2. **Depois de formatar:** abra o app, vá em **Meu Setup → Importar perfil** e clique **Revisar e aplicar**.
3. Na revisão, o app diagnostica o PC e mostra **o que falta**: programas a instalar e otimizações com estado atual → novo, riscos e se exige reinício. Itens já feitos ou incompatíveis aparecem bloqueados com o motivo. Desmarque o que não quiser.
4. **Aplicar selecionados** → confirmação única → (como administrador) ponto de restauração → aplicação item a item → resumo.
5. Instale manualmente o que não tem pacote oficial (NVIDIA App / AMD Software / AMD Chipset): **Instalações → Página oficial**. Depois, **Verificar instalados** confirma.
6. Reinicie se algum item pediu.

## Telas

| Tela | Para que serve |
|------|----------------|
| **Dashboard** | Resumo do hardware e recomendações medidas (monitor abaixo da frequência máxima, RAM fora da velocidade nominal, single channel, driver de vídeo, Resizable BAR desligado, saúde/espaço dos discos, versão do Windows) e a receita G-SYNC/FreeSync da Blur Busters com o limite de FPS calculado para cada monitor de alta frequência. |
| **Hardware** | CPU, GPU (VRAM e driver), placa-mãe/BIOS, módulos de RAM, SSDs (saúde; temperatura/desgaste em modo administrador), Windows, monitores, rede e drivers principais. |
| **Instalações** | Catálogo de 32 apps por categoria (inclui o DDU para reinstalação limpa do driver de vídeo). Seleção múltipla e por categoria, detecção do que já está instalado (inclusive fora do WinGet), instalar/atualizar em fila com status por item. "Cancelar fila" não interrompe o instalador em andamento, só os próximos. Itens de outro fabricante de hardware aparecem como "Não se aplica". |
| **Aplicativos do Windows** | Remove apps pré-instalados da sua conta (Clima, Dicas, Solitaire, Cortana, Skype…), agrupados em *Pode remover*, *Remova se não usar*, *Mantenha se joga pela Xbox/Game Pass* e *Outros apps da Store*. Microsoft Store, WinGet, codecs, runtimes, painéis de driver e apps instalados por fora nunca aparecem. Cada remoção vai para o Histórico e pode ser desfeita em "Removidos pelo app". Perfis do Meu Setup também guardam a lista de apps a remover depois de formatar. |
| **Otimização Windows** | Ajustes de Gaming (inclui desligar a aceleração do mouse), Desempenho (inclui "efeitos visuais: melhor desempenho", visual mais simples e mais leve) e Sistema (inclui desligar apps da Microsoft Store em segundo plano). Cada card: descrição, evidência, estado atual × recomendado, reinício/admin, detalhes (objetivo, benefício, efeitos colaterais, compatibilidade, fonte), **Aplicar** e **Restaurar**. |
| **Otimização avançada** | HVCI e limpeza de elementos de boot (BCD) com confirmação explícita, e a classificação dos ajustes que o app **não** aplica de propósito (Core Parking, Timer Resolution, MMCSS, serviços em massa, Nagle etc.) com o motivo. |
| **Segurança** | Nunca desliga Defender, Firewall, Windows Update ou a Proteção contra Adulteração. Mostra o estado do Defender e mede o uso de CPU do processo em tempo real; limita o percentual de CPU das varreduras agendadas (reversível); pausa o Windows Update por 1 a 5 semanas pelo mesmo mecanismo oficial do botão "Pausar atualizações" das Configurações; atalho para a tela de Segurança do Windows, para você mesmo desativar algo por lá. |
| **Rede** | Adaptadores (IP, gateway, DNS, MTU), troca de DNS (Cloudflare/Google/automático, restaurável), latência/jitter/perda (50 pings), MTU do caminho, diagnóstico TCP/IP, processos com conexões, **processos com mais uso de CPU agora** (amostra de 3 s — deixe um jogo aberto e amostre de novo para ver o que compete com ele) e opções de economia de energia da placa. |
| **Limpeza** | Análise com lista de arquivos antes de apagar (temporários, cache do Windows Update, relatórios de erro, caches de shader DirectX/NVIDIA/AMD), programas de inicialização (ativar/desativar, registrado no Histórico), SFC/DISM, espaço em disco e maiores programas. |
| **Benchmark** | Captura com PresentMon (FPS médio, 1% e 0,1% low, frame time, CPU/GPU ocupadas, latência até a tela) + sensores do HWiNFO64. Importa CSV do PresentMon e capturas do CapFrameX. Compara grupos "antes" × "depois". |
| **Meu Setup** | Perfis Balanced / Gaming / Extreme e seus perfis (criar, salvar seleção, duplicar, exportar, importar, excluir). |
| **Histórico** | Toda alteração com valor original e novo. Restaurar uma, uma categoria ou tudo; exportar/importar backup; criar ponto de restauração. |
| **Configurações** | Reabrir como administrador e abrir a pasta de logs. |

## Perfis de otimização

- **Balanced** — Modo de Jogo, TRIM, arquivo de paginação automático. Nada que reduza segurança.
- **Gaming** — Balanced + Game DVR desligado, HAGS, VRR, otimizações de jogos em janela (Win11), plano Alto desempenho (exceto Ryzen X3D de dois CCDs), USB Selective Suspend e ASPM do PCIe desligados.
- **Extreme** — Gaming + estado mínimo do processador 100%, HVCI desligado e limpeza de `useplatformclock`/`disabledynamictick` — **todos desmarcados**: você escolhe um a um.

Ao criar um perfil a partir do PC, ajustes avançados encontrados já aplicados entram como **opcionais (desmarcados)**, para nunca desligar uma proteção sem você escolher.

## Como medir se uma otimização ajudou

1. **Benchmark → Baixar PresentMon** (uma vez; o arquivo é conferido pelo SHA-256 oficial).
2. Opcional: abra o **HWiNFO64** em modo Sensores e ative **Settings → Shared Memory Support** para registrar temperaturas, clocks e uso de GPU.
3. Abra o app como administrador, informe o executável do jogo, grupo **antes**, e capture **3 vezes ou mais** o mesmo trecho do jogo.
4. Aplique a otimização (e reinicie, se pedido).
5. Capture de novo 3+ vezes com grupo **depois**.
6. **Comparar antes × depois.** O veredito só diz "Melhora consistente" quando a diferença supera a variação entre execuções; com menos de 3 execuções por lado é sempre "Inconclusivo". O app nunca estima ganhos.

## Restaurar e reverter

- **Uma otimização:** botão **Restaurar** no card, ou **Histórico → Restaurar**.
- **Categoria ou tudo:** **Histórico → Restaurar categoria / Restaurar tudo** (do mais recente para o mais antigo).
- Se um valor foi alterado **fora do app** depois de aplicado, o app mostra atual × aplicado × original e só sobrescreve se você confirmar.
- Antes de alterar a configuração de inicialização (BCD), o app exporta o BCD inteiro para a pasta de dados. Para voltar: `bcdedit /import <arquivo>` como administrador.
- Ponto de restauração do Windows: **Histórico → Criar ponto de restauração** (o Windows ignora o pedido se já criou um nas últimas 24 h; a Proteção do Sistema precisa estar ativa).

## Onde ficam os dados

`%LOCALAPPDATA%\GamingSetupManager\`

| Item | Caminho |
|------|---------|
| Histórico de alterações | `changes.json` |
| Perfis | `profiles\*.json` |
| Execuções de benchmark | `benchmarks\*.json` |
| PresentMon baixado | `tools\` |
| Backups do BCD | `bcd-backup-*` |
| Logs (14 dias) | `logs\gsm-AAAAMMDD.log` |

## O que o app nunca faz

- Desativar Windows Defender, Firewall, Windows Update, UAC ou SmartScreen.
- Desativar serviços do Windows em massa.
- Baixar executáveis fora do WinGet oficial ou do PresentMon verificado por hash.
- Apagar arquivos sem mostrar a lista antes; tocar em Documentos, saves ou pastas de jogos.
- Salvar senhas, tokens ou dados pessoais em perfis (o formato não tem campos para isso e a importação descarta campos desconhecidos).
- Prometer ganho de FPS.

## Limitações conhecidas

- **Executável não assinado** → aviso do SmartScreen.
- **Progresso das instalações** é por estado (na fila / instalando / concluído), não em porcentagem — a saída do WinGet não fornece % confiável.
- **"Atualizar"** só age em apps que o WinGet reconhece; apps instalados por fora devem ser atualizados por eles mesmos. A lista de "atualizações disponíveis" não é exibida antes de clicar.
- **Ajustes de energia** valem para o plano de energia ativo e para o modo "na tomada".
- **DNS** é configurado só para IPv4.
- **Sensores** (temperaturas, clocks, uso de GPU) exigem o HWiNFO64 com Shared Memory ativo; o uso de banda por processo não é medido.
- **LatencyMon** não tem automação; o app só abre a página oficial.
- Recursos exclusivos do Windows 11 aparecem como incompatíveis no Windows 10.

## Compilar a partir do código

Requer o SDK do .NET 10 (o `global.json` fixa a versão 10). Nesta máquina ele foi instalado por usuário em `%LOCALAPPDATA%\Microsoft\dotnet` e não está no PATH — use `& "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe"` no lugar de `dotnet`, ou instale o SDK do .NET 10 normalmente.

```powershell
dotnet test
```

```powershell
dotnet publish src/GSM.App -c Release -o publish
```

O resultado é `publish\GamingSetupManager.exe` (autocontido, ~65 MB). Detalhes de arquitetura e a pesquisa de cada otimização: [PLANEJAMENTO.md](PLANEJAMENTO.md).
