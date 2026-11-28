# Gaming Setup Manager

Aplicativo desktop (WPF, .NET 10) para preparar, otimizar e manter um PC de jogos depois de cada formatação — com diagnóstico, instalações oficiais via WinGet, otimizações classificadas por evidência, histórico com restauração, limpeza com pré-visualização, ferramentas de rede, perfis exportáveis e benchmark antes/depois.

- **Uso:** [docs/USO.md](docs/USO.md)
- **Planejamento, arquitetura e pesquisa das otimizações:** [docs/PLANEJAMENTO.md](docs/PLANEJAMENTO.md)

## Estrutura

```
src/GSM.App     Interface WPF (MVVM, WPF-UI): Views, ViewModels, Controls
src/GSM.Core    Lógica: Hardware, Installation, Tweaks (+ journal), Cleanup, Startup, Network, Profiles, Benchmark, Execution
tests/          xUnit (catálogo, journal/reversão, limpeza, perfis, métricas, parsers)
```

## Build

```powershell
dotnet test
```

```powershell
dotnet publish src/GSM.App -c Release -o publish
```
