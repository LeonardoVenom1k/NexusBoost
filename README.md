# NexusBoost

> Versão atual: 1.9.5

O NexusBoost solicita permissão administrativa uma vez ao abrir. Isso permite acessar sensores de hardware e capturar FPS real do processo selecionado com o PresentMon oficial.

**Central de desempenho do computador para Windows**

NexusBoost prepara o PC para jogos com uma interface moderna em preto e vermelho. O modo Boost registra o plano de energia atual, ativa alto desempenho e restaura a configuração original ao ser desligado ou quando o aplicativo é fechado.

## Recursos

- Monitoramento ao vivo de CPU, GPU, memória, disco e temperaturas, com leitura adicional pela API AMD ADL.
- Modo Boost reversível com restauração automática.
- Confirmação pós-aplicação: o painel informa apenas ajustes relidos e validados no Windows.
- Modo Extremo administrativo com snapshot e restauração.
- Perfis de aplicativos em segundo plano separados por jogo.
- Diagnóstico de energia, armazenamento, RAM, HAGS, rede e inicialização.
- Histórico recente de carga e pico térmico.
- Aba de desempenho com gráficos de CPU, GPU, RAM e temperatura.
- Overlay não invasivo para confirmar Boost e prioridade durante a gameplay.
- Som próprio incorporado para todas as notificações do aplicativo.
- Limpeza confirmada de temporários e caches gráficos.
- Atualizações pelo canal oficial de [Releases](https://github.com/LeonardoVenom1k/NexusBoost/releases).

## Executar

Requisitos: Windows 10/11 e .NET 8 Desktop Runtime.

```powershell
dotnet run --project src/NexusBoost/NexusBoost.csproj
```

## Compilar

```powershell
dotnet build NexusBoost.sln -c Release
```

Veja o [Manual do Produto](docs/MANUAL.md), a [Arquitetura](docs/ARQUITETURA.md) e a [análise de overclock](docs/OVERCLOCK-ROADMAP.md).

## Segurança

O NexusBoost evita ajustes sem benefício comprovado. Alterações do Boost são verificadas após a aplicação, registradas e restauradas; aplicativos são fechados normalmente e podem ser reabertos. Overclock não faz parte da versão 1.9.5.

