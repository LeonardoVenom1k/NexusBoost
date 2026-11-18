# NexusBoost

**Central de desempenho do computador para Windows**

NexusBoost prepara o PC para jogos com uma interface moderna em preto e vermelho. O modo Boost registra o plano de energia atual, ativa alto desempenho e restaura a configuração original ao ser desligado ou quando o aplicativo é fechado.

## Recursos

- Monitoramento ao vivo de CPU, memória e disco.
- Modo Boost reversível com restauração automática.
- Limpeza confirmada de arquivos temporários com mais de 7 dias.
- Recomendações de aplicativos visíveis que consomem mais memória.
- Interface premium com quatro telas, navegação lateral, medidores luminosos e animação de estado configurável.
- Nenhum encerramento automático de processos e nenhuma alteração permanente de registro.

## Executar

Requisitos: Windows 10/11 e .NET 8 Desktop Runtime.

```powershell
dotnet run --project src/NexusBoost/NexusBoost.csproj
```

## Compilar

```powershell
dotnet build NexusBoost.sln -c Release
```

Veja o [Manual do Produto](docs/MANUAL.md) e a [Arquitetura](docs/ARQUITETURA.md).

## Segurança

O NexusBoost evita “otimizações” agressivas sem benefício comprovado. A limpeza exige confirmação e limita-se à pasta temporária do usuário. Salve seu trabalho antes de fechar qualquer aplicativo sugerido.

